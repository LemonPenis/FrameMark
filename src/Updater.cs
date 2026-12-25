using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace FrameMark
{
    internal sealed class UpdateRelease
    {
        public Version Version;
    }

    // No automatic network access. Only Check and Install contact GitHub.
    internal static class Updater
    {
        public const string Repository = "LemonPenis/FrameMark";
        const string Exe = "FrameMark.exe";
        const string Releases = "https://github.com/" + Repository + "/releases/";
        const string Relaunch = "--framemark-updated";
        const string EventPrefix = @"Local\FrameMark-Ready-";
        static EventWaitHandle started;

        internal static bool AllowedAssetHost(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                uri.UserInfo == "" && uri.Fragment == "" && (uri.Host == "release-assets.githubusercontent.com" ||
                uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com");
        }

        // Read public web resources only. No credentials, git subprocesses,
        // browser session or anonymous REST API quota are required.
        static T Get<T>(Uri url, CancellationToken token, Func<HttpWebResponse,T> read)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            for (int attempt=0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                var r = (HttpWebRequest)WebRequest.Create(url);
                r.AllowAutoRedirect = false;
                r.UseDefaultCredentials = false;
                r.UserAgent = "FrameMark-Windows";
                r.Timeout = r.ReadWriteTimeout = 20000;
                r.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                try
                {
                    using (token.Register(r.Abort))
                    using (var response = (HttpWebResponse)r.GetResponse())
                        return read(response);
                }
                catch (WebException ex)
                {
                    using (var response = ex.Response as HttpWebResponse)
                    {
                        token.ThrowIfCancellationRequested();
                        int code = response == null ? 0 : (int)response.StatusCode;
                        if (attempt == 0 && (code == 0 || code >= 500))
                        {
                            if (token.WaitHandle.WaitOne(600)) token.ThrowIfCancellationRequested();
                            continue;
                        }
                        if (code == 404) throw new IOException("未找到公开发行文件，请稍后重试。");
                        throw new IOException("连接 GitHub 失败，请稍后重试。" + (code == 0 ? "" : " HTTP " + code));
                    }
                }
                catch (IOException) { token.ThrowIfCancellationRequested(); throw; }
            }
        }

        static string Redirect(HttpWebResponse response)
        {
            int status = (int)response.StatusCode;
            if (status != 302 && status != 301 && status != 303 && status != 307 && status != 308)
                throw new InvalidDataException("未获取到 GitHub 正式版本。");
            return response.Headers["Location"];
        }

        // Accept only the canonical tag format produced by tools/Publish.ps1.
        // Build both asset paths locally from the same tag, pinning the version
        // even if a new release arrives between the check and installation.
        internal static UpdateRelease Parse(string location, Version current)
        {
            const string prefix = Releases + "tag/v";
            Version raw;
            if (string.IsNullOrEmpty(location) || !location.StartsWith(prefix,StringComparison.Ordinal) ||
                !Version.TryParse(location.Substring(prefix.Length),out raw) ||
                raw.Build < 0 || raw.Revision != -1 || location != prefix + raw.ToString(3))
                throw new InvalidDataException("更新地址或版本号无效。");
            var version = new Version(raw.Major, raw.Minor, raw.Build, 0);
            return version <= current ? null : new UpdateRelease { Version=version };
        }

        public static UpdateRelease Check(CancellationToken token)
        {
            return ReadLatest(Assembly.GetExecutingAssembly().GetName().Version,token);
        }

        static UpdateRelease ReadLatest(Version current, CancellationToken token)
        {
            return Parse(Get(new Uri(Releases+"latest"),token,Redirect),current);
        }

        static byte[] ReadAsset(HttpWebResponse response, int limit, CancellationToken token)
        {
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
                if (target.Length == 0) throw new InvalidDataException("更新文件为空。");
                return target.ToArray();
            }
        }

        static byte[] Download(Version version, string file, int limit, CancellationToken token)
        {
            var url = new Uri(Releases + "download/v" + version.ToString(3) + "/" + file);
            return Get(url,token,response => {
                if (response.StatusCode == HttpStatusCode.OK) return ReadAsset(response,limit,token);
                Uri target;
                if (!Uri.TryCreate(Redirect(response),UriKind.Absolute,out target) || !AllowedAssetHost(target))
                    throw new InvalidDataException("更新下载地址不受信任，操作已停止。");
                return Get(target,token,r => ReadAsset(r,limit,token));
            });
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
            var signature = Download(release.Version,Exe+".sig",1024,token);
            var program = Download(release.Version,Exe,32*1024*1024,token);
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
