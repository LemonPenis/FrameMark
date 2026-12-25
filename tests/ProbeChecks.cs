using System;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class ProbeChecks
    {
        static void Check(bool success, string label)
        {
            if (!success) throw new Exception("Probe: " + label);
        }

        public static void Run(string directory)
        {
            var token = CancellationToken.None;
            string root = Directory.CreateDirectory(Path.Combine(directory, "素材 probe")).FullName;
            string output = Directory.CreateDirectory(Path.Combine(root, "导出")).FullName;
            string sub = Directory.CreateDirectory(Path.Combine(root, "导出2")).FullName;
            string movie = Path.Combine(root, "原片 test.MP4");
            string image = Path.Combine(root, "原图.jpg");
            string rotated = Path.Combine(sub, "旋转.mp4");
            string poster = Path.Combine(output, "音频和封面.mp4");
            string photo = Path.Combine(output, "EXIF.jpg");

            Cli.Ffmpeg(new[] {
                "-f", "lavfi", "-i", "color=s=320x200:r=10:d=1.2",
                "-f", "lavfi", "-i", "anullsrc=cl=mono:r=16000:d=2",
                "-map", "1:a", "-map", "0:v", "-vf", "setsar=3/2", "-c:v", "libx264", "-c:a", "aac", movie
            }, token);
            var video = Probe.Read(movie, token);
            Check(!video.IsImage && video.HasAudio && video.StreamIndex == 1, "absolute video stream");
            Check(video.Width == 320 && video.Height == 200 && Math.Abs(video.PixelAspect - 1.5) < .001, "anamorphic");
            Check(Math.Abs(video.Duration - 1.2) < .01, "duration must ignore longer audio");
            Cli.Ffmpeg(new[] { "-display_rotation", "90", "-i", movie, "-c", "copy", rotated }, token);
            var portrait = Probe.Read(rotated, token);
            Check(portrait.Width == 200 && portrait.Height == 320 && Math.Abs(portrait.PixelAspect - 2.0 / 3) < .001, "rotation");

            Cli.Ffmpeg(new[] { "-i", movie, "-frames:v", "1", "-update", "1", image }, token);
            var still = Probe.Read(image, token);
            Check(still.IsImage && !still.HasAudio && still.Duration == 0 && still.Width == 320 && still.Height == 200, "JPEG");
            // Add JPEG APP1 with EXIF Orientation=6 to verify frame-level display matrix handling.
            var bytes = File.ReadAllBytes(image);
            byte[] exif = { 255,225,0,34,69,120,105,102,0,0,73,73,42,0,8,0,0,0,1,0,18,1,3,0,1,0,0,0,6,0,0,0,0,0,0,0 };
            using (var file = File.Create(photo))
            {
                file.Write(bytes, 0, 2);
                file.Write(exif, 0, exif.Length);
                file.Write(bytes, 2, bytes.Length - 2);
            }
            var upright = Probe.Read(photo, token);
            Check(upright.Width == 200 && upright.Height == 320, "rotated JPEG");

            Cli.Ffmpeg(new[] { "-i", movie, "-i", image, "-map", "0:a", "-map", "1:v",
                "-c", "copy", "-disposition:v:0", "attached_pic", poster }, token);
            bool rejected = false;
            try { Probe.Read(poster, token); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "audio cover art");

            File.WriteAllText(Path.Combine(root, "notes.txt"), "ignored");
            Check(Probe.Find(root, false, root, null, token).Count == 2, "top level only");
            var files = Probe.Find(root, true, output, new[] { image.ToUpperInvariant(), null }, token);
            Check(files.Count == 2 && files.Contains(movie) && files.Contains(rotated), "exclude output tree and logo");
            Check(Probe.Find(root, true, root, null, token).Count == 5, "same input and output");
            bool cancelled = false;
            try { Probe.Find(root, true, output, null, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancel scan");
        }
    }
}
