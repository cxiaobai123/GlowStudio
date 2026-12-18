using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using OleDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using WpfDataObject = System.Windows.IDataObject;

namespace CaptureOneGlow;

internal sealed record DroppedImage(string Path, bool IsTemporary, string? OriginalName = null);
internal sealed record DroppedBatch(IReadOnlyList<DroppedImage> Files, int SkippedCount);

internal static class ImageDrop
{
    private const string FileDescriptor = "FileGroupDescriptorW";
    private const string FileContents = "FileContents";
    private const string MissingImage = "拖放没有提供可读取的图片文件。请拖入已导出的图片，或在 Capture One 选择「编辑方式」。";
    private const string UnsupportedImage = "这个格式无法读取。如果是 RAW，请在 Capture One 用「编辑方式」生成 TIFF，以保留调色。";
    private const long MaxVirtualFileLength = 512L * 1024 * 1024;

    internal static bool HasImages(WpfDataObject data)
    {
        try
        {
            return data.GetDataPresent(DataFormats.FileDrop, autoConvert: false)
                || data is OleDataObject source && HasVirtualFile(source);
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    internal static DroppedImage Read(WpfDataObject data)
    {
        try
        {
            string? path = null;
            if (data.GetDataPresent(DataFormats.FileDrop, autoConvert: false)
                && data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] files)
            {
                if (files.Length > 1)
                    throw new InvalidDataException("每次拖入一张图片。");

                if (files.Length == 1 && Path.IsPathFullyQualified(files[0]))
                {
                    path = Path.GetFullPath(files[0]);
                    if (IsSupported(path) && File.Exists(path))
                        return new DroppedImage(path, IsTemporary: false);
                }
            }

            if (data is OleDataObject source && HasVirtualFile(source))
                return MaterializeVirtualFile(source);

            throw new InvalidDataException(path is not null && !IsSupported(path) ? UnsupportedImage : MissingImage);
        }
        catch (ExternalException ex)
        {
            throw new IOException(MissingImage, ex);
        }
    }

    internal static DroppedBatch ReadBatch(WpfDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop, autoConvert: false)
                && data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] files && files.Length > 1)
            {
                var sources = new List<DroppedImage>();
                foreach (var path in files)
                {
                    if (Path.IsPathFullyQualified(path) && IsSupported(path) && File.Exists(path))
                        sources.Add(new DroppedImage(Path.GetFullPath(path), false));
                }

                if (sources.Count == 0)
                    throw new InvalidDataException(UnsupportedImage);
                return new DroppedBatch(sources, files.Length - sources.Count);
            }

            return new DroppedBatch([Read(data)], 0);
        }
        catch (ExternalException ex)
        {
            throw new IOException(MissingImage, ex);
        }
    }

    internal static bool IsSupported(string path) => TiffDocument.IsSupportedPath(path);

    private static bool HasVirtualFile(OleDataObject source)
    {
        var format = Format(FileDescriptor, TYMED.TYMED_HGLOBAL, -1);
        return source.QueryGetData(ref format) == 0;
    }

    private static DroppedImage MaterializeVirtualFile(OleDataObject source)
    {
        var (name, length) = ReadDescriptor(source);
        if (!IsSupported(name))
            throw new InvalidDataException(UnsupportedImage);

        if (length is <= 0 or > MaxVirtualFileLength)
            throw new InvalidDataException("拖入的图片为空或超过 512 MB。请改为拖入磁盘上的文件。");

        var tempPath = Path.Combine(Path.GetTempPath(), $"CaptureOneGlow-{Guid.NewGuid():N}{Path.GetExtension(name)}");
        var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                CopyVirtualContents(source, file, length);
                if (file.Length == 0 || length is not null && file.Length != length)
                    throw new InvalidDataException("拖入的图片数据不完整。请从资源管理器拖入原文件。");
            }

            return new DroppedImage(tempPath, IsTemporary: true, OriginalName: name);
        }
        catch
        {
            FileSafety.DeleteTemporary(tempPath);
            throw;
        }
    }

    private static (string Name, long? Length) ReadDescriptor(OleDataObject source)
    {
        const int descriptorHeader = sizeof(uint);
        const int nameOffset = 72;
        const int nameCapacity = 260;
        const int sizeHighOffset = 64;
        const int fileSizeFlag = 0x40;
        var format = Format(FileDescriptor, TYMED.TYMED_HGLOBAL, -1);
        source.GetData(ref format, out var medium);
        try
        {
            if (medium.tymed != TYMED.TYMED_HGLOBAL || GlobalSize(medium.unionmember) < descriptorHeader)
                throw new InvalidDataException(MissingImage);

            var data = GlobalLock(medium.unionmember);
            if (data == IntPtr.Zero)
                throw new InvalidDataException(MissingImage);

            try
            {
                int count = Marshal.ReadInt32(data);
                if (count > 1)
                    throw new InvalidDataException("每次拖入一张图片。");

                if (count != 1 || GlobalSize(medium.unionmember) < descriptorHeader + nameOffset + nameCapacity * sizeof(char))
                    throw new InvalidDataException(MissingImage);

                var descriptor = IntPtr.Add(data, descriptorHeader);
                var rawName = Marshal.PtrToStringUni(IntPtr.Add(descriptor, nameOffset), nameCapacity) ?? "";
                var terminator = rawName.IndexOf('\0');
                if (terminator < 1)
                    throw new InvalidDataException(MissingImage);

                var name = Path.GetFileName(rawName[..terminator]);
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException(MissingImage);

                long? length = null;
                if ((Marshal.ReadInt32(descriptor) & fileSizeFlag) != 0)
                {
                    var high = (uint)Marshal.ReadInt32(descriptor, sizeHighOffset);
                    var low = (uint)Marshal.ReadInt32(descriptor, sizeHighOffset + sizeof(uint));
                    if (high != 0 || low > MaxVirtualFileLength)
                        throw new InvalidDataException("拖入的图片超过 512 MB。请改为拖入磁盘上的文件。");
                    length = low;
                }

                return (name, length);
            }
            finally
            {
                GlobalUnlock(medium.unionmember);
            }
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    private static void CopyVirtualContents(OleDataObject source, Stream output, long? length)
    {
        var format = Format(FileContents, TYMED.TYMED_ISTREAM, 0);
        if (source.QueryGetData(ref format) != 0)
            format.tymed = TYMED.TYMED_HGLOBAL;

        source.GetData(ref format, out var medium);
        try
        {
            switch (medium.tymed)
            {
                case TYMED.TYMED_ISTREAM when medium.unionmember != IntPtr.Zero:
                    CopyComStream(medium.unionmember, output);
                    break;
                case TYMED.TYMED_HGLOBAL:
                    CopyGlobalMemory(medium.unionmember, output, length);
                    break;
                default:
                    throw new InvalidDataException(MissingImage);
            }
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    private static void CopyComStream(IntPtr pointer, Stream output)
    {
        var stream = (IStream)Marshal.GetObjectForIUnknown(pointer);
        var readSize = Marshal.AllocCoTaskMem(sizeof(int));
        try
        {
            byte[] buffer = new byte[64 * 1024];
            while (true)
            {
                Marshal.WriteInt32(readSize, 0);
                stream.Read(buffer, buffer.Length, readSize);
                int count = Marshal.ReadInt32(readSize);
                if (count == 0)
                    return;
                if (count < 0 || count > buffer.Length || output.Length + count > MaxVirtualFileLength)
                    throw new InvalidDataException("拖入的图片数据无效或超过 512 MB。请改为拖入磁盘上的文件。");

                output.Write(buffer, 0, count);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(readSize);
            if (Marshal.IsComObject(stream))
                Marshal.ReleaseComObject(stream);
        }
    }

    private static void CopyGlobalMemory(IntPtr handle, Stream output, long? expectedLength)
    {
        ulong capacity = GlobalSize(handle);
        ulong length = expectedLength is long bytes ? (ulong)bytes : capacity;
        if (length == 0 || length > capacity || length > MaxVirtualFileLength)
            throw new InvalidDataException("拖入的图片数据无效或超过 512 MB。请改为拖入磁盘上的文件。");

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
            throw new InvalidDataException(MissingImage);

        try
        {
            byte[] buffer = new byte[64 * 1024];
            for (int offset = 0; offset < (int)length;)
            {
                int count = Math.Min(buffer.Length, (int)length - offset);
                Marshal.Copy(IntPtr.Add(pointer, offset), buffer, 0, count);
                output.Write(buffer, 0, count);
                offset += count;
            }
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static FORMATETC Format(string name, TYMED medium, int index) => new()
    {
        cfFormat = unchecked((short)DataFormats.GetDataFormat(name).Id),
        dwAspect = DVASPECT.DVASPECT_CONTENT,
        lindex = index,
        tymed = medium
    };

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nuint GlobalSize(IntPtr handle);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
