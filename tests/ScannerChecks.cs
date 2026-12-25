using System;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class ScannerChecks
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new Exception("LogoScanner: " + message);
        }

        static bool Near(double a, double b) { return Math.Abs(a - b) < .000001; }

        public static void Run(string directory)
        {
            var token = CancellationToken.None;
            string root = Directory.CreateDirectory(Path.Combine(directory, "扫描 test")).FullName;
            string image = Path.Combine(root, "红色.png");
            string movie = Path.Combine(root, "原始.mp4");
            string rotated = Path.Combine(root, "旋转.mp4");
            Cli.Ffmpeg(new[] { "-f", "lavfi", "-i", "color=red:s=800x400", "-frames:v", "1",
                "-update", "1", image }, token);
            var photo = Probe.Read(image, token);
            var stills = LogoScanner.Read(photo, token);
            Check(stills.Count == 1 && stills[0].Width == 640 && stills[0].Height == 320, "still dimensions");
            Check(stills[0].Rgb.Length == 640 * 320 * 3 && stills[0].Rgb[0] > 235 &&
                  stills[0].Rgb[1] < 20 && stills[0].Rgb[2] < 20, "RGB24 order");

            // The first second is black, the body lime and the five-second end card blue.
            // A red mark in the top-right rotates to the top-left.
            Cli.Ffmpeg(new[] {
                "-f", "lavfi", "-i", "color=lime:s=300x200:r=20:d=10",
                "-vf", "drawbox=c=black:t=fill:enable='lt(t,1)',drawbox=c=blue:t=fill:enable='gte(t,5)'," +
                "drawbox=x=224:y=0:w=76:h=100:c=red:t=fill,setsar=4/3", "-c:v", "libx264", movie
            }, token);
            Cli.Ffmpeg(new[] { "-display_rotation", "90", "-i", movie, "-c", "copy", rotated }, token);
            var video = Probe.Read(rotated, token);
            var samples = LogoScanner.Read(video, token);
            Check(samples.Count == 5, "sample count");
            for (int i = 0; i < samples.Count; i++)
            {
                var frame = samples[i];
                Check(frame.Width == 320 && frame.Height == 640 && frame.Rgb.Length == 320 * 640 * 3, "rotation and SAR");
                int center = 3 * (320 * 320 + 160);
                Check(frame.Rgb[0] > 235 && frame.Rgb[2] < 20, "rotated mark");
                Check(frame.Rgb[center + 2] < 20, "sampled end card");
                Check(i == 0 ? frame.Rgb[center + 1] < 20 : frame.Rgb[center + 1] > 235, "sample timing");
            }

            var hit = new LogoHit { X = .1, Y = .2, W = .3, H = .4, Method = "test", Score = .85 };
            Check(LogoScanner.Project(null, video, 1080, 1920) == null, "null hit");
            var same = LogoScanner.Project(hit, photo, 800, 400);
            Check(same != hit && same.X == hit.X && same.W == hit.W && same.Y == hit.Y && same.H == hit.H, "image copy");
            var tall = LogoScanner.Project(hit, video, 1080, 1920);
            Check(Near(tall.X, (60 + 96.0) / 1080) && Near(tall.W, 288.0 / 1080) &&
                  Near(tall.Y, .2) && Near(tall.H, .4) && tall.Method == hit.Method && tall.Score == hit.Score, "side padding");
            var wide = LogoScanner.Project(hit, new Media { Width = 16, Height = 9 }, 1080, 1080);
            Check(Near(wide.X, .1) && Near(wide.W, .3) && Near(wide.Y, (236 + 608 * .2) / 1080)
                  && Near(wide.H, 608 * .4 / 1080), "vertical padding");
            Check(hit.X == .1 && hit.Y == .2 && hit.W == .3 && hit.H == .4, "input mutated");

            bool cancelled = false;
            try { LogoScanner.Read(video, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancel scan");
        }
    }
}
