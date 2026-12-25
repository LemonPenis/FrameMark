using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace FrameMark
{
    internal sealed class UpdateRelease
    {
        public Version Version;
        internal long ExeId, SignatureId;
        internal string AuthTool;
    }

    // No automatic network access. Only Check and Install contact GitHub.
    internal static class Updater
    {
        public const string Repository = "LemonPenis/FrameMark";
        const string Exe = "FrameMark.exe";
        const string Api = "https://api.github.com/repos/" + Repository + "/releases/";
        const string SignIn = "无法访问 " + Repository + " 的正式版本。请在 Git 凭据管理器或 GitHub CLI 登录有此仓库读取权限的账号，并确认已发布正式版本。";
        const string Relaunch = "--framemark-updated";
        const string EventPrefix = @"Local\FrameMark-Ready-";
        static EventWaitHandle started;

        sealed class AccessFailure : InvalidOperationException
        {
            public AccessFailure() : base(SignIn) { }
        }

        // Use installed clients, never search the app or media folder for a
        // credential helper. Output stays in memory, never on the command line.
        static string Credential(string tool, CancellationToken token)
        {
            if (tool == null) return null;
            token.ThrowIfCancellationRequested();
            bool git = tool == "git";
            var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs") };
            string file = roots.Where(Path.IsPathRooted).Select(root =>
                Path.Combine(root,git ? @"Git\cmd\git.exe" : @"GitHub CLI\gh.exe")).FirstOrDefault(File.Exists);
            if (file == null) return null;
            var psi = new ProcessStartInfo(file, git ? "-c credential.interactive=false credential fill" : "auth token --hostname github.com") {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            psi.EnvironmentVariables["GCM_INTERACTIVE"] = "Never";
            psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            psi.EnvironmentVariables["GH_PROMPT_DISABLED"] = "1";
            foreach (var key in new[] { "GIT_DIR","GIT_WORK_TREE","GIT_ASKPASS","SSH_ASKPASS","GIT_CONFIG_COUNT","GIT_CONFIG_PARAMETERS" })
                psi.EnvironmentVariables.Remove(key);
            try
            {
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    p.BeginErrorReadLine();
                    if (git) p.StandardInput.Write("protocol=https\nhost=github.com\npath=" + Repository + ".git\n\n");
                    p.StandardInput.Close();
                    var clock = Stopwatch.StartNew();
                    while (!p.WaitForExit(100))
                        if (token.IsCancellationRequested || clock.ElapsedMilliseconds > 12000)
                        {
                            p.Kill();
                            token.ThrowIfCancellationRequested();
                            return null;
                        }
                    token.ThrowIfCancellationRequested();
                    if (p.ExitCode != 0 || !output.Wait(1000)) return null;
                    string value = output.Result.Trim();
                    if (git)
                    {
                        var line = value.Split('\n').FirstOrDefault(s => s.StartsWith("password=",StringComparison.Ordinal));
                        if (line == null) return null;
                        value = line.Substring(9).TrimEnd('\r');
                    }
                    return value.Length > 0 && value.Length < 4096 && value.All(c => c > ' ' && c < 127) ? value : null;
                }
            }
            catch (IOException) { return null; }
            catch (Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static bool AllowedAssetHost(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                uri.UserInfo == "" && uri.Fragment == "" && (uri.Host == "release-assets.githubusercontent.com" ||
                uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com");
        }

        static byte[] Download(string endpoint, string access, bool asset, int limit, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Uri url = new Uri(Api + endpoint);
            for (int hop=0; hop<=1; hop++)
            {
                token.ThrowIfCancellationRequested();
                var r = (HttpWebRequest)WebRequest.Create(url);
                r.AllowAutoRedirect = false;
                r.UserAgent = "FrameMark-Windows";
                r.Accept = asset ? "application/octet-stream" : "application/vnd.github+json";
                r.Timeout = r.ReadWriteTimeout = 25000;
                r.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                if (hop == 0 && access != null) r.Headers[HttpRequestHeader.Authorization] = "Bearer " + access;
                try
                {
                    using (token.Register(r.Abort))
                    using (var response = (HttpWebResponse)r.GetResponse())
                    {
                        if (asset && hop == 0 && response.StatusCode == HttpStatusCode.Found)
                        {
                            // Follow a single GitHub asset redirect using a fresh
                            // request. Never forward the Authorization header.
                            if (!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out url) || !AllowedAssetHost(url))
                                throw new InvalidDataException("更新下载地址不受信任，操作已停止。");
                            continue;
                        }
                        if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                            throw new InvalidDataException("更新响应异常或文件过大。");
                        using (var source = response.GetResponseStream())
                        using (var target = new MemoryStream())
                        {
                            var buffer = new byte[65536];
                            int n;
                            while ((n = source.Read(buffer,0,buffer.Length)) != 0)
                            {
                                token.ThrowIfCancellationRequested();
                                if (target.Length + n > limit) throw new InvalidDataException("更新文件过大。");
                                target.Write(buffer,0,n);
                            }
                            return target.ToArray();
                        }
                    }
                }
                catch (WebException ex)
                {
                    using (var response = ex.Response as HttpWebResponse)
                    {
                        token.ThrowIfCancellationRequested();
                        int code = response == null ? 0 : (int)response.StatusCode;
                        if (hop == 0 && (code == 401 || code == 403 || code == 404)) throw new AccessFailure();
                        // Do not expose a signed redirect URL in errors.
                        throw new IOException("连接 GitHub 失败，请稍后重试。" + (code == 0 ? "" : " HTTP " + code));
                    }
                }
                catch (IOException) { token.ThrowIfCancellationRequested(); throw; }
            }
            throw new InvalidDataException("更新下载重定向异常。");
        }

        sealed class Asset
        {
            public long id { get; set; }
            public string name { get; set; }
            public string state { get; set; }
        }

        sealed class Release
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Asset[] assets { get; set; }
        }

        internal static UpdateRelease Parse(string json, Version current)
        {
            Release info;
            try { info = new JavaScriptSerializer { RecursionLimit = 20 }.Deserialize<Release>(json); }
            catch (ArgumentException) { throw new InvalidDataException("无法读取 GitHub 版本信息。"); }
            if (info == null || info.draft || info.prerelease || string.IsNullOrEmpty(info.tag_name))
                throw new InvalidDataException("未获取到有效的正式版本。");
            string tag = info.tag_name;
            if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) tag = tag.Substring(1);
            Version version;
            if (!Version.TryParse(tag,out version)) throw new InvalidDataException("发行标签不是有效的版本号。");
            version = new Version(version.Major,version.Minor,Math.Max(0,version.Build),Math.Max(0,version.Revision));
            if (version <= current) return null;
            var release = new UpdateRelease { Version = version };
            foreach (var item in info.assets ?? new Asset[0])
            {
                if (item == null || item.state != "uploaded" || item.id <= 0) continue;
                if (item.name == Exe) release.ExeId = item.id;
                if (item.name == Exe + ".sig") release.SignatureId = item.id;
            }
            if (release.ExeId == 0 || release.SignatureId == 0 || release.SignatureId == release.ExeId)
                throw new InvalidDataException("新版缺少程序或签名文件，请等待发布完成后重试。");
            return release;
        }

        public static UpdateRelease Check(CancellationToken token)
        {
            return ReadLatest(Assembly.GetExecutingAssembly().GetName().Version,token);
        }

        static UpdateRelease ReadLatest(Version current, CancellationToken token)
        {
            foreach (var tool in new[] { "git", "gh", null })
            {
                string access = Credential(tool,token);
                if (tool != null && access == null) continue;
                try
                {
                    var json = Download("latest",access,false,2097152,token);
                    var release = Parse(Encoding.UTF8.GetString(json),current);
                    if (release != null) release.AuthTool = tool;
                    return release;
                }
                catch (AccessFailure) { if (tool == null) throw; }
            }
            throw new AccessFailure();
        }

        internal static void Verify(byte[] program, byte[] signature, string publicKey, Version expected)
        {
            bool valid;
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags=CspProviderFlags.CreateEphemeralKey }))
            {
                rsa.FromXmlString(publicKey);
                valid = rsa.KeySize >= 2048 && signature.Length == rsa.KeySize/8 &&
                    rsa.VerifyData(program, "SHA256", signature);
            }
            if (!valid) throw new InvalidDataException("新版签名校验失败，已拒绝安装。");
            // Inspect the manifest without loading the authenticated executable
            // into this AppDomain. A failed update must be safe to retry.
            string temp = Path.Combine(Path.GetTempPath(),"FrameMark-" + Guid.NewGuid().ToString("N") + ".tmp");
            var file = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            try
            {
                using (file) file.Write(program,0,program.Length);
                WithVerifiedFile(temp,program,delegate {
                    var identity = AssemblyName.GetAssemblyName(temp);
                    if (identity.Name != "FrameMark" || identity.Version != expected)
                        throw new InvalidDataException("安装文件与发行版本不匹配，已拒绝安装。");
                });
            }
            finally { File.Delete(temp); }
        }

        static void WithVerifiedFile(string path, byte[] program, Action<string> action)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(f))
            {
                if (f.Length != program.Length || !reader.ReadBytes(program.Length).SequenceEqual(program))
                    throw new InvalidDataException("更新文件写入后校验失败。");
                action(path);
            }
        }

        static byte[] FetchProgram(UpdateRelease release, CancellationToken token)
        {
            string access = Credential(release.AuthTool,token);
            if (release.AuthTool != null && access == null) throw new AccessFailure();
            var signature = Download("assets/" + release.SignatureId.ToString(CultureInfo.InvariantCulture),access,true,1024,token);
            var program = Download("assets/" + release.ExeId.ToString(CultureInfo.InvariantCulture),access,true,32*1024*1024,token);
            token.ThrowIfCancellationRequested();
            Verify(program,signature,UpdateTrust.PublicKeyXml,release.Version);
            return program;
        }

#if CHECKS
        internal static Version VerifyLatestForChecks(CancellationToken token)
        {
            var release = ReadLatest(new Version(0,0,0,0),token);
            if (release == null) throw new InvalidDataException("无有效版本。");
            FetchProgram(release,token);
            return release.Version;
        }
#endif

        public static void Install(UpdateRelease release, CancellationToken token)
        {
            var current = Assembly.GetExecutingAssembly();
            if (release == null || release.Version <= current.GetName().Version)
                throw new InvalidOperationException("当前版本无需更新。");
            var target = current.Location;
            if (!string.Equals(Path.GetFileName(target),Exe,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请将程序名恢复为 FrameMark.exe 后再更新。");
            var program = FetchProgram(release,token);
            token.ThrowIfCancellationRequested();
            // Do not interrupt a swap halfway through. Only one updater may
            // modify the current installation at a time.
            using (var guard = new FileStream(target + ".updating", FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                if (AssemblyName.GetAssemblyName(target).Version != current.GetName().Version)
                    throw new IOException("程序文件已变更，请关闭本窗口后重新打开。");
                Replace(target,program,StartAndWait);
            }
        }

        internal static string Replace(string target, byte[] program, Action<string> start)
        {
            string id = Guid.NewGuid().ToString("N");
            string staging = target + "." + id + ".new", backup = target + "." + id.Substring(0,12) + ".bak";
            bool created = false;
            try
            {
                using (var f = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    f.Write(program,0,program.Length);
                    f.Flush(true);
                }
                // Same-volume atomic replacement. Keep a uniquely named backup
                // instead of overwriting any pre-existing user files.
                File.Replace(staging,target,backup);
                created = false;
            }
            catch
            {
                if (!File.Exists(target) && File.Exists(backup)) File.Move(backup,target);
                throw;
            }
            finally
            {
                if (created && File.Exists(staging)) File.Delete(staging);
            }

            try
            {
                // Deny writes or renames until the verified program has started.
                WithVerifiedFile(target,program,start);
                return backup;
            }
            catch (Exception ex)
            {
                try
                {
                    // The old process still maps its backup image. ReplaceFile
                    // needs a writable source, so restore a fresh copy of it.
                    File.Copy(backup,staging);
                    try { File.Replace(staging,target,null); }
                    finally { if (File.Exists(staging)) File.Delete(staging); }
                }
                catch (Exception restore)
                {
                    throw new IOException("新版未能正常启动，请关闭程序并将备份恢复为 FrameMark.exe。\n备份位置 " + backup, restore);
                }
                throw new IOException("新版启动失败，已恢复原版本。\n" + ex.Message, ex);
            }
        }

        static void StartAndWait(string target)
        {
            string id = Guid.NewGuid().ToString("N");
            using (var ready = new EventWaitHandle(false,EventResetMode.ManualReset,EventPrefix+id))
            using (var process = Process.Start(new ProcessStartInfo(target, Relaunch + " " + id) {
                WorkingDirectory = Path.GetDirectoryName(target), UseShellExecute = false
            }))
            {
                var timer = Stopwatch.StartNew();
                while (!ready.WaitOne(100))
                {
                    if (process.HasExited) throw new IOException("新版程序提前退出。");
                    if (timer.ElapsedMilliseconds > 30000) throw new IOException("等待新版窗口超时。");
                }
            }
        }

        // Startup arguments identify only a randomly named signal, never a
        // program path, a download location, credentials, or a shell command.
        public static bool HandleStartup(string[] args)
        {
            if (args.Length == 0 || args[0] != Relaunch) return false;
            Guid id;
            if (args.Length != 2 || !Guid.TryParseExact(args[1],"N",out id)) return true;
            try { started = EventWaitHandle.OpenExisting(EventPrefix + id.ToString("N")); }
            catch (WaitHandleCannotBeOpenedException) { return true; }
            return false;
        }

        public static void NotifyReady()
        {
            if (started == null) return;
            using (started) started.Set();
            started = null;
        }
    }
}
