using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PhaseOne.Plugin;

namespace CaptureOneGlowBridge
{
    public sealed class GlowRoundTripPlugin : IEditingPlugin
    {
        private readonly PluginAction action = new PluginAction("辉光工作台 · 回传成品", "GlowRoundTrip");
        private readonly string workbench;

        public GlowRoundTripPlugin()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "CaptureOneGlowV41.exe"))
        {
        }

        internal GlowRoundTripPlugin(string workbenchPath)
        {
            workbench = workbenchPath;
        }

        public IEnumerable<PluginAction> GetEditingActions(IDictionary<string, int> formats)
        {
            yield return action;
        }

        public IEnumerable<FileHandlingPluginTask> GetTasks(PluginAction selected, IEnumerable<string> files)
        {
            if (selected == null || selected.Identifier != action.Identifier || files == null)
                yield break;
            var selection = files.Where(file => !string.IsNullOrWhiteSpace(file)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (selection.Length != 0)
                yield return new FileHandlingPluginTask(Guid.NewGuid(), selected, selection);
        }

        public PluginActionImageResult StartEditingTask(FileHandlingPluginTask task, ReportProgress progress)
        {
            if (task == null || task.PluginAction == null || task.PluginAction.Identifier != action.Identifier)
                return new PluginActionImageResult();
            if (!File.Exists(workbench))
                throw new FileNotFoundException("找不到桌面上的 CaptureOneGlowV41.exe。", workbench);

            string[] inputs = task.Files.Select(Path.GetFullPath).ToArray();
            if (inputs.Length == 0)
                return new PluginActionImageResult();
            if (inputs.Any(path => !IsTiff(path)))
                throw new InvalidOperationException("请在 Capture One 的「编辑方式」中选择 TIFF 格式。");

            // Returned files must remain beside Capture One's temporary exports so it can move them into the session.
            string folder = Path.GetDirectoryName(inputs[0]);
            string mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CaptureOneGlow", "NativeJobs");
            Directory.CreateDirectory(mailbox);
            string job = Path.Combine(mailbox, Guid.NewGuid().ToString("N"));
            string request = job + ".request";
            string result = job + ".result";
            string cancel = job + ".cancel";
            var copies = new List<string>();
            var returned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string input in inputs)
                    copies.Add(CopyForEditing(input, folder));
                File.WriteAllLines(request, copies);

                bool cancelled = progress != null && progress(0, copies.Count, "正在打开辉光工作台");
                if (cancelled)
                    return new PluginActionImageResult();
                using (var child = StartWorkbench(request))
                {
                    while (!child.WaitForExit(1200))
                    {
                        if (!cancelled && IsCancelled(progress, copies.Count))
                        {
                            File.WriteAllText(cancel, string.Empty);
                            cancelled = true;
                        }
                    }
                    if (cancelled)
                        return new PluginActionImageResult();
                    if (child.ExitCode != 0)
                        throw new InvalidOperationException("辉光工作台退出，Capture One 没有收到处理结果。");
                }
                if (File.Exists(result))
                {
                    var allowed = new HashSet<string>(copies, StringComparer.OrdinalIgnoreCase);
                    returned.UnionWith(File.ReadLines(result).Where(path => allowed.Contains(path) && File.Exists(path)));
                }
                if (progress != null)
                    progress(returned.Count, copies.Count, "辉光成品已回传");
                return new PluginActionImageResult(copies.Where(returned.Contains).ToArray());
            }
            finally
            {
                foreach (string copy in copies.Where(path => !returned.Contains(path)))
                    TryDelete(copy);
                TryDelete(request);
                TryDelete(result);
                TryDelete(cancel);
            }
        }

        private Process StartWorkbench(string request)
        {
            var options = new ProcessStartInfo(workbench)
            {
                Arguments = "--capture-one-native \"" + request + "\"",
                WorkingDirectory = Path.GetDirectoryName(workbench),
                UseShellExecute = false
            };
            var child = Process.Start(options);
            if (child == null)
                throw new InvalidOperationException("无法启动辉光工作台。");
            return child;
        }

        private static string CopyForEditing(string source, string folder)
        {
            string stem = Path.GetFileNameWithoutExtension(source) + "_辉光";
            string temporary = Path.Combine(folder, ".glow-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temporary, false);
                for (int suffix = 0; suffix < 10000; suffix++)
                {
                    string filename = stem + (suffix == 0 ? "" : "-" + suffix) + ".tif";
                    string path = Path.Combine(folder, filename);
                    try
                    {
                        File.Move(temporary, path);
                        return path;
                    }
                    catch (IOException)
                    {
                        if (!File.Exists(path))
                            throw;
                    }
                }
                throw new IOException("辉光成品文件名重复过多。");
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        private static bool IsCancelled(ReportProgress progress, int count)
        {
            if (progress == null)
                return false;
            try { return progress(0, count, "等待辉光工作台回传成品"); }
            catch (InvalidOperationException) { return true; }
            catch (System.ServiceModel.CommunicationException) { return true; }
            catch (TimeoutException) { return true; }
        }

        private static bool IsTiff(string path)
        {
            return path.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
