using System.IO;
using System.Windows;
using System.Windows.Threading;

// SPDX-License-Identifier: GPL-3.0-only
// 原版软件：光效工作台 · 制作者：空之白 · 署名要求见 NOTICE.md
namespace CaptureOneGlow;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is [NativeRoundTrip.Argument, var request])
            {
                var job = NativeRoundTrip.Open(request);
                GlowLog.Write("startup.native", new { paths = job.Paths });
                var isolatedApp = new Application();
                var workspace = new MainWindow(job.Paths, job);
                return isolatedApp.Run(workspace);
            }

            string[] paths = LaunchInbox.NormalizeArguments(args);
            GlowLog.Write(paths.Length == 0 ? "startup.workspace" : "startup.files", new { paths });
            using var inbox = new LaunchInbox();
            if (!inbox.ClaimOrForward(paths))
                return 0;

            CleanRetiredImages();
            var app = new Application();
            var window = new MainWindow(paths);
            if (paths.Length == 0) window.OfferGuide();
            inbox.Start((files, token) => window.Dispatcher.InvokeAsync(() =>
            {
                if (files.Length > 0)
                    window.ReceiveCaptureOneFiles(files);
                else
                {
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                }
            },
                DispatcherPriority.Background, token).Task);
            return app.Run(window);
        }
        catch (System.Windows.Markup.XamlParseException ex)
        {
            GlowLog.Write("startup.ui.failed", error: ex);
            MessageBox.Show($"界面加载失败。{ex.Message}\n已将详情记录在 {Path.Combine(PresetLibrary.Home, "logs")}",
                "光效工作台", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException
            or InvalidDataException or ArgumentException)
        {
            GlowLog.Write("startup.failed", error: ex);
            string message = ex is UnauthorizedAccessException
                ? "无法连接辉光窗口。请确认辉光工具和 Capture One 由同一 Windows 用户以相同权限运行，再重新发送图片。"
                : ex.Message;
            MessageBox.Show(message, "辉光工具 · 无法接收图片", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }

    private static void CleanRetiredImages()
    {
        var cache = Path.Combine(AppContext.BaseDirectory, ".glow-retired");
        try
        {
            if (!Directory.Exists(cache) || File.GetAttributes(cache).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var path in Directory.EnumerateFiles(cache, "*.tmp"))
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _) ||
                    File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                if (System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductName is "Capture One 光效工作台" or "幻构 · Cos 场照后期" or "光效工作台 · Cos 场照后期")
                    File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            GlowLog.Write("update.cleanup.deferred", error: ex);
        }
    }
}
