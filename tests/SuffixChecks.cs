using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;

namespace FrameMark
{
    internal static class SuffixChecks
    {
        static void Check(bool okay, string label)
        {
            if (!okay) throw new Exception("Suffix: " + label);
        }

        static void Reject(Media source, string suffix)
        {
            try { Batch.FileName(source, suffix); }
            catch (ArgumentException) { return; }
            throw new Exception("Invalid suffix accepted on " + source.Path);
        }

        public static void Run(string root)
        {
            var clip = new Media { Path = "预告.v2.mov" };
            Check(Batch.FileName(clip, Batch.DefaultSuffix) == "预告.v2_映标.mp4", "legacy suffix");
            Check(Batch.FileName(clip, "-LUXI 01") == "预告.v2-LUXI 01.mp4", "literal suffix");
            Check(Batch.FileName(clip, "") == "预告.v2.mp4", "empty suffix");
            var photo = new Media { Path = "图片.jpeg", IsImage = true };
            Check(Batch.FileName(photo, "成片") == "图片成片.jpg", "JPEG extension");
            foreach (string value in new[] { " ", "　", " test", "test ", "../x", @"..\x", "x:y", "*", "?", "\"", "<", ">", "|", "\n", "x\ty" })
                Reject(clip, value);
            Reject(clip, new string('x', 250));
            Reject(new Media { Path = "CO.mov" }, "N");

            string folder = Directory.CreateDirectory(Path.Combine(root, "后缀检查-" + Guid.NewGuid().ToString("N"))).FullName;
            string original = Path.Combine(folder, "素材.png");
            using (var b = new Bitmap(64, 32)) b.Save(original, ImageFormat.Png);
            var job = new RenderJob { Source = new Media { Path = original, Width = 64, Height = 32, IsImage = true } };
            var bytes = File.ReadAllBytes(original);
            string duplicate = Batch.Write(job, folder, "", null, CancellationToken.None);
            Check(Path.GetFileName(duplicate) == "素材_2.png" && File.Exists(duplicate), "same-folder output");
            Check(bytes.SequenceEqual(File.ReadAllBytes(original)), "preserved original");
            string custom = Batch.Write(job, folder, "_终稿", null, CancellationToken.None);
            Check(Path.GetFileName(custom) == "素材_终稿.png" && File.Exists(custom), "custom output");
        }
    }
}
