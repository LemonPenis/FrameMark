using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace FrameMark
{
    internal static class Cli
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private static string Locate(string exe)
        {
            var root = AppDomain.CurrentDomain.BaseDirectory;
            var dirs = new[] {
                Path.Combine(root, "ffmpeg", "bin"), Path.Combine(root, "ffmpeg"), root,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg")
            };
            foreach (string dir in dirs)
            {
                string candidate = Path.Combine(dir, exe);
                if (File.Exists(candidate)) return candidate;
            }
            foreach (string raw in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string dir = raw.Trim().Trim('"');
                try
                {
                    if (dir.Length == 0 || !Path.IsPathRooted(dir)) continue;
                    string candidate = Path.Combine(dir, exe);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            throw new FileNotFoundException("找不到 " + exe + "，请将包含 FFmpeg 和 FFprobe 的完整 bin 文件夹放在程序目录的 ffmpeg 文件夹中。");
        }

        public static void Check() { Locate("ffmpeg.exe"); Locate("ffprobe.exe"); }

        // Win32 command line escaping. Each argument stays separate, including paths with spaces.
        internal static string Quote(string value)
        {
            var command = new StringBuilder("\"");
            int slashes = 0;
            foreach (char ch in value)
            {
                if (ch == '\\') { slashes++; continue; }
                command.Append('\\', ch == '"' ? slashes * 2 + 1 : slashes);
                command.Append(ch);
                slashes = 0;
            }
            return command.Append('\\', slashes * 2).Append('"').ToString();
        }

        public static string Ffprobe(string[] args, CancellationToken token)
        {
            return Utf8.GetString(Run("ffprobe.exe", "-v error", args, token, null));
        }

        public static byte[] Ffmpeg(string[] args, CancellationToken token, Action<string> onErrorLine = null)
        {
            return Run("ffmpeg.exe", "-hide_banner -nostdin -loglevel error -y", args, token, onErrorLine);
        }

        private static byte[] Run(string exe, string options, string[] args, CancellationToken token, Action<string> callback)
        {
            token.ThrowIfCancellationRequested();
            var psi = new ProcessStartInfo(Locate(exe), options + " " + string.Join(" ", Array.ConvertAll(args, Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = Utf8
            };
            using (var process = new Process { StartInfo = psi })
            using (var data = new MemoryStream())
            {
                var errors = new StringBuilder();
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs ev) {
                    if (String.IsNullOrEmpty(ev.Data)) return;
                    if (callback != null) callback(ev.Data);
                    if (errors.Length > 12000) errors.Remove(0, errors.Length - 6000);
                    errors.AppendLine(ev.Data);
                };
                process.Start();
                using (token.Register(delegate {
                    try { if (!process.HasExited) process.Kill(); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }))
                {
                    process.BeginErrorReadLine();
                    process.StandardOutput.BaseStream.CopyTo(data);
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0)
                    {
                        var reason = errors.ToString().Trim();
                        throw new InvalidDataException(exe + " 处理失败 (" + process.ExitCode + ") " + reason);
                    }
                }
                return data.ToArray();
            }
        }
    }
}
