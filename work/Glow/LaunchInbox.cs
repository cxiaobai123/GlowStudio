using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace CaptureOneGlow;

internal sealed class LaunchInbox : IDisposable
{
    private const int MaxFiles = 1024;
    private const int MaxPathLength = 32_767;
    private const int MaxPayloadBytes = 1_048_576;
    private const int RecentRequestLimit = 2048;
    private const byte Accepted = 1;
    private const byte Rejected = 2;
    private const PipeOptions PipeAccess = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(12);
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 4 };

    private readonly string pipeName;
    private readonly Mutex mutex;
    private readonly CancellationTokenSource shutdown = new();
    private bool ownsMutex;
    private Task? listener;

    internal LaunchInbox()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User?.Value ?? throw new UnauthorizedAccessException("无法识别当前 Windows 用户。");
        using var process = Process.GetCurrentProcess();
        pipeName = $"CaptureOneGlowV41.Inbox.{user}.{process.SessionId}";
        mutex = new Mutex(initiallyOwned: false, name: $@"Local\{pipeName}");
    }

    internal static string[] NormalizeArguments(string[] args)
    {
        if (args.Length > MaxFiles)
            throw new InvalidDataException($"一次最多接收 {MaxFiles} 张图片。");

        var paths = new string[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(args[i]))
                throw new InvalidDataException("收到了空的图片路径。请在 Capture One 重新发送图片。");

            paths[i] = Path.GetFullPath(args[i]);
            if (paths[i].Length > MaxPathLength)
                throw new InvalidDataException("图片路径过长。请先把图片放到较短的文件夹路径。");
        }

        return paths;
    }

    // The startup thread owns the mutex until the listener and application both stop.
    internal bool ClaimOrForward(string[] paths)
    {
        var stopwatch = Stopwatch.StartNew();
        byte[]? frame = null;
        do
        {
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }

            if (ownsMutex)
                return true;

            frame ??= CreateFrame(paths);
            var remaining = JoinTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
                break;

            byte status = SendAsync(frame, remaining).GetAwaiter().GetResult();
            if (status == Accepted)
                return false;
            if (status == Rejected)
                throw new InvalidDataException("辉光窗口拒绝了这组图片。请使用绝对路径并分批重试。");

            Thread.Sleep(Random.Shared.Next(24, 55));
        }
        while (stopwatch.Elapsed < JoinTimeout);

        throw new TimeoutException("无法把图片加入已打开的辉光窗口。请关闭辉光工具后，从 Capture One 重新发送这组图片。");
    }

    internal void Start(Func<string[], CancellationToken, Task> receive)
    {
        if (!ownsMutex || listener is not null)
            throw new InvalidOperationException("The launch inbox has already been claimed or did not acquire the mutex.");

        var server = CreateServer();
        listener = ListenAsync(server, receive, shutdown.Token);
    }

    private NamedPipeServerStream CreateServer() => new(pipeName, PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeAccess);

    private async Task ListenAsync(NamedPipeServerStream server, Func<string[], CancellationToken, Task> receive,
        CancellationToken stopping)
    {
        var recent = new HashSet<Guid>();
        var requestOrder = new Queue<Guid>();
        while (true)
        {
            using (server)
            {
                try
                {
                    await server.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                    using var connection = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    connection.CancelAfter(TimeSpan.FromSeconds(4));
                    var token = connection.Token;
                    Request? request = await ReadRequestAsync(server, token).ConfigureAwait(false);
                    if (request is not null && !recent.Contains(request.Id))
                    {
                        await receive(request.Paths, token).ConfigureAwait(false);
                        recent.Add(request.Id);
                        requestOrder.Enqueue(request.Id);
                        if (requestOrder.Count > RecentRequestLimit)
                            recent.Remove(requestOrder.Dequeue());
                    }

                    await server.WriteAsync(new byte[] { request is null ? Rejected : Accepted }, token).ConfigureAwait(false);
                    // Keep the handle open until the client has received the reply and closed its side.
                    await server.ReadAsync(new byte[1], token).ConfigureAwait(false);
                }
                catch (IOException) { }
                catch (OperationCanceledException) { }
            }

            if (stopping.IsCancellationRequested)
                return;

            server = CreateServer();
        }
    }

    private async Task<byte> SendAsync(byte[] frame, TimeSpan remaining)
    {
        using var timeout = new CancellationTokenSource(remaining < TimeSpan.FromSeconds(3) ? remaining : TimeSpan.FromSeconds(3));
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeAccess);
        try
        {
            await client.ConnectAsync(300, timeout.Token).ConfigureAwait(false);
            await client.WriteAsync(frame, timeout.Token).ConfigureAwait(false);
            byte[] reply = new byte[1];
            await client.ReadExactlyAsync(reply, timeout.Token).ConfigureAwait(false);
            return reply[0];
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException)
        {
            return 0;
        }
    }

    private static byte[] CreateFrame(string[] paths)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new Request(Guid.NewGuid(), paths), JsonOptions);
        if (payload.Length > MaxPayloadBytes)
            throw new InvalidDataException("这一批图片的路径太长。请分批发送。");

        var frame = new byte[sizeof(int) + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, sizeof(int));
        return frame;
    }

    private static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxPayloadBytes)
            return null;

        byte[] data = new byte[length];
        await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
        try
        {
            var request = JsonSerializer.Deserialize<Request>(data, JsonOptions);
            return request is not null && request.Id != Guid.Empty && request.Paths is { Length: <= MaxFiles }
                && request.Paths.All(path => !string.IsNullOrWhiteSpace(path) && path.Length <= MaxPathLength
                    && path.IndexOf('\0') < 0 && Path.IsPathFullyQualified(path)) ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            shutdown.Cancel();
            listener?.GetAwaiter().GetResult();
        }
        finally
        {
            if (ownsMutex)
                mutex.ReleaseMutex();
            mutex.Dispose();
            shutdown.Dispose();
        }
    }

    private sealed record Request(Guid Id, string[] Paths);
}
