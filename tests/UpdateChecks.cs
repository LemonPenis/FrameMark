using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace FrameMark
{
    internal static class UpdateChecks
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Updater: " + name);
        }

        static void Reject(Action operation, string name)
        {
            try { operation(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Updater accepted " + name);
        }

        public static void Run(string root)
        {
            const string tags = "https://github.com/LemonPenis/FrameMark/releases/tag/";
            var now = new Version(1,3,0,0);
            var next = Updater.Parse(tags + "v1.3.1",now);
            Check(next.Version == new Version(1,3,1,0),"new public release");
            Check(Updater.Parse(tags + "v1.3.0",now) == null,"current");
            Check(Updater.Parse(tags + "v1.2.99",now) == null,"no downgrade");
            foreach (var value in new[] { null, "", tags + "v1.3.1-beta", tags + "v1.3.1/other",
                tags + "v1.3.1?x", tags + "v1.3.1.1", tags + "v01.3.1", tags + "v1.3",
                tags.Replace("https:","http:") + "v1.3.1", tags.Replace("FrameMark","Other") + "v1.3.1",
                tags.Replace("github.com","github.com.invalid") + "v1.3.1" })
                Reject(() => Updater.Parse(value,now), "invalid tag or repository");
            Check(Updater.AllowedAssetHost(new Uri("https://release-assets.githubusercontent.com/file?x=2")), "GitHub assets");
            foreach (var text in new[] { "http://release-assets.githubusercontent.com/file", "https://example.com/file",
                "https://objects.githubusercontent.com.evil.invalid/", "https://objects.githubusercontent.com:444/file",
                "https://user@objects.githubusercontent.com/file", "https://api.github.com/" })
                Check(!Updater.AllowedAssetHost(new Uri(text)), "redirect " + text);

            // Sign only the local test payload with an ephemeral key. The real
            // private key stays out of tests.
            var local = Assembly.GetExecutingAssembly().GetName().Version;
            var path = Path.GetFullPath(Path.Combine(root,"..","..","dist",local.ToString(3),"FrameMark.exe"));
            byte[] payload = File.ReadAllBytes(path);
            using (var rsa = new RSACryptoServiceProvider(2048, new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey }))
            {
                string key = rsa.ToXmlString(false);
                var signature = rsa.SignData(payload,"SHA256");
                Updater.Verify(payload,signature,key,local);
                Reject(() => Updater.Verify(payload,signature,key,new Version(0,0,0,0)), "incorrect release tag");
                Reject(() => Updater.Verify(payload,signature,UpdateTrust.PublicKeyXml,local), "untrusted key");
                payload[1] ^= 1;
                Reject(() => Updater.Verify(payload,signature,key,local), "altered executable");
                payload[1] ^= 1;
                Reject(() => Updater.Verify(payload,new byte[0],key,local), "missing signature");
            }

            string folder = Directory.CreateDirectory(Path.Combine(root,"更新检查-" + Guid.NewGuid().ToString("N"))).FullName;
            string file = Path.Combine(folder,"测试.bin");
            File.WriteAllText(file,"before");
            var backup = Updater.Replace(file,Encoding.UTF8.GetBytes("after"), p => Check(File.ReadAllText(p)=="after", "replaced"));
            Check(File.ReadAllText(backup)=="before" && File.ReadAllText(file)=="after","backup");
            bool failed = false;
            try { Updater.Replace(file,payload,p => { throw new IOException("test launch failure"); }); }
            catch (IOException) { failed = true; }
            Check(failed && File.ReadAllText(file)=="after" && File.ReadAllText(backup)=="before","rollback");
            Check(!Directory.EnumerateFiles(folder,"*.new").Any(),"no incomplete files");
        }
    }
}
