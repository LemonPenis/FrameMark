using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;

namespace FrameMark
{
    internal static class RenderChecks
    {
        private static readonly CancellationToken Token = CancellationToken.None;

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception("Render: " + description);
        }

        private static Bitmap Snapshot(Media media, int width, int height, double seconds)
        {
            using (var stream = new MemoryStream(Renderer.Preview(media, width, height, seconds, Token)))
            using (var bitmap = new Bitmap(stream))
                return new Bitmap(bitmap);
        }

        public static void Run(string directory)
        {
            string root = Directory.CreateDirectory(Path.Combine(directory, "渲染 checks")).FullName;
            string video = Path.Combine(root, "红蓝 4x3.mp4");
            string tail = Path.Combine(root, "新尾版.mp4");
            string rotated = Path.Combine(root, "旋转.mp4");
            string image = Path.Combine(root, "透明图.png");
            string logo = Path.Combine(root, "透明标.png");
            using (var b = new Bitmap(301, 213))
            {
                for (int y = 0; y < b.Height; y++)
                    for (int x = 0; x < b.Width; x++)
                        if (x > 65 || y > 66)
                            b.SetPixel(x, y, Color.FromArgb(128, y < 107 ? Color.Red : Color.Blue));
                b.Save(image, ImageFormat.Png);
            }
            using (var b = new Bitmap(80, 40))
            {
                // Two columns with a large gap and one small transparent hole.
                using (var g = Graphics.FromImage(b))
                {
                    g.FillRectangle(Brushes.White, 20, 10, 10, 20);
                    g.FillRectangle(Brushes.White, 50, 10, 10, 20);
                }
                for (int y = 19; y < 21; ++y)
                    for (int x = 24; x < 26; ++x) b.SetPixel(x, y, Color.Transparent);
                b.Save(logo, ImageFormat.Png);
            }
            Cli.Ffmpeg(new[] {
                "-f", "lavfi", "-i", "color=red:s=160x120:d=1:r=24,drawbox=x=0:y=60:w=160:h=60:c=blue:t=fill",
                "-f", "lavfi", "-i", "anullsrc=r=16000:cl=mono:d=0.25", "-map", "1:a", "-map", "0:v",
                "-c:v", "libx264", "-c:a", "aac", video
            }, Token);
            Cli.Ffmpeg(new[] { "-f", "lavfi", "-i",
                "color=yellow:s=320x180:d=0.5:r=30,drawbox=x=0:y=90:w=320:h=90:c=green:t=fill",
                "-c:v", "libx264", tail }, Token);
            Cli.Ffmpeg(new[] { "-display_rotation", "90", "-i", tail, "-c", "copy", rotated }, Token);

            var job = new RenderJob {
                Source = Probe.Read(video, Token), Logo = Probe.Read(logo, Token), Tail = Probe.Read(tail, Token),
                Width = 1920, Height = 1080, KeepSeconds = .6, Output = Path.Combine(root, "横屏.mp4"),
                Box = new LogoBox { X = .2, Y = .4, W = .3, H = .2, Blur = true }
            };
            using (var file = File.OpenRead(logo))
                job.Logo.Ink = LogoGeometry.Measure(BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), 80, 40);
            var ink = job.Logo.Ink;
            Check(ink != null && ink.X == 20 && ink.Y == 10 && ink.W == 40 && ink.H == 20, "measure transparent margins");
            using (var preview = Snapshot(job.Source, job.Width, job.Height, .3))
            {
                var side = preview.GetPixel(20, preview.Height / 2);
                Check(side.R > 60 && side.B > 60, "blurred border");
                Check(preview.GetPixel(600, 310).R > 220 && preview.GetPixel(600, 365).B > 220, "sharp center");
            }
            double progress = 0;
            Renderer.Export(job, value => progress = value, Token);
            var result = Probe.Read(job.Output, Token);
            Check(progress == 1 && result.Width == 1920 && result.Height == 1080, "landscape size");
            Check(result.HasAudio && Math.Abs(result.Duration - 1.1) < .01, "trim + silent tail");
            using (var before = Snapshot(result, job.Width, job.Height, .4))
            using (var after = Snapshot(result, job.Width, job.Height, .8))
            {
                var blend = before.GetPixel(357, 329);
                var white = before.GetPixel(297, 310);
                var yellow = after.GetPixel(297, 310);
                Check(blend.R > 70 && blend.B > 40 && blend.G < 40, "blur around silhouette");
                Check(before.GetPixel(420, 329).B < 30 && before.GetPixel(780, 329).B < 30,
                    "wide inner gap and exterior remain sharp");
                Check(white.R > 220 && white.G > 220 && white.B > 220, "video logo after margin removal");
                Check(yellow.R > 210 && yellow.G > 210 && yellow.B < 30 && after.GetPixel(420, 329).R > 220,
                    "no logo or blur on tail");
            }

            job.Tail = job.Source;
            job.Source = Probe.Read(rotated, Token);
            job.Width = 1080; job.Height = 1920; job.KeepSeconds = job.Source.Duration;
            job.Output = Path.Combine(root, "竖屏.mp4");
            Renderer.Export(job, null, Token);
            result = Probe.Read(job.Output, Token);
            Check(result.Width == 1080 && result.Height == 1920, "no display matrix applied twice");
            Check(result.HasAudio && Math.Abs(result.Duration - 1.5) < .01, "silent main + audio tail");

            job.Height = 1080;
            job.Tail = null;
            job.Box = new LogoBox { X = -233.0 / 1080, Y = -31.0 / 1080, W = .3, H = .15, Blur = true };
            job.Output = Path.Combine(root, "方屏.mp4");
            Renderer.Export(job, null, Token);
            result = Probe.Read(job.Output, Token);
            Check(result.Width == 1080 && result.Height == 1080 && !result.HasAudio, "silent square");
            using (var b = Snapshot(result, 1080, 1080, .2))
                Check(b.GetPixel(35, 24).B > 210 && b.GetPixel(100, 24).B < 30, "negative video position");

            job.Source = Probe.Read(image, Token);
            job.Tail = Probe.Read(tail, Token);
            job.Width = 301;
            job.Height = 213;
            job.Box = new LogoBox { X = 40.0 / 301, Y = 77.0 / 213, W = 120.0 / 301, H = 60.0 / 213, Blur = true };
            job.Output = Path.Combine(root, "只贴标.png");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
            {
                Check(b.Width == 301 && b.Height == 213, "image retains odd dimensions");
                var blend = b.GetPixel(72, 106);
                Check(blend.A == 128 && blend.B > 65 && blend.R > 65 && blend.G < 10, "image blur retains partial alpha");
                int feather = b.GetPixel(74, 106).B;
                Check(blend.B > feather + 15 && feather > b.GetPixel(77, 106).B + 15 && b.GetPixel(80, 106).B == 0,
                    "blur tapers gradually and ends before the patch boundary");
                Check(b.GetPixel(54, 106).B > 65 && b.GetPixel(54, 106).R > 65, "small transparent hole filled");
                Check(b.GetPixel(10, 106).B == 0 && b.GetPixel(10, 107).R == 0 && b.GetPixel(100, 106).B == 0,
                    "large inner gap and exterior stay sharp");
                Check(b.GetPixel(12, 23).A == 0 && b.GetPixel(43, 83).A == 255, "trimmed mark over transparent image");
            }
            job.Box.Blur = false;
            job.Output = Path.Combine(root, "清晰.jpg");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
                Check(b.Width == 301 && b.Height == 213 && b.GetPixel(100, 104).B < 30 && b.GetPixel(44, 90).G > 220,
                    "JPEG overlay without blur");
            job.Box = new LogoBox { X = 100.0 / 301, Y = 77.0 / 213, W = 40.0 / 301, H = 40.0 / 213,
                Cover = true, Blur = false };
            job.Output = Path.Combine(root, "自动覆盖.png");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
                Check(b.GetPixel(83, 80).G > 235 && b.GetPixel(155, 112).G > 235 && b.GetPixel(120, 105).A == 128,
                    "cover mode fills the target while retaining aspect and interior transparency");
            // A square badge shows through the gap between the two white
            // strokes unless a second, local mask protects the entire target.
            string badge = Path.Combine(root, "方标.png");
            using (var b = new Bitmap(301, 213))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(128, 40, 65, 120));
                    g.FillRectangle(Brushes.Red, 200, 35, 60, 60);
                    g.FillRectangle(Brushes.Lime, 151, 93, 6, 10);
                }
                b.Save(badge, ImageFormat.Png);
            }
            var replace = new RenderJob {
                Source = Probe.Read(badge,Token), Logo = job.Logo, Width = 301, Height = 213,
                Box = new LogoBox { X=200.0/301, Y=35.0/213, W=60.0/301, H=60.0/213, Cover=true, Blur=true },
                Output = Path.Combine(root, "柔和遮蔽.png")
            };
            Renderer.Export(replace,null,Token);
            using (var b = new Bitmap(replace.Output))
            using (var stream = new MemoryStream(Renderer.Preview(replace,0,Token)))
            using (var preview = new Bitmap(stream))
            {
                Color center = b.GetPixel(230,65);
                Check(center.R < 55 && center.B > 105 && center.A == 255, "surrounding colours in a wide transparent gap");
                foreach (var x in new[] { 200, 259 })
                    foreach (var y in new[] { 35, 94 })
                        Check(b.GetPixel(x,y).R < 55 && b.GetPixel(x,y).B > 105, "opaque square corners under irregular mark");
                Check(b.GetPixel(153,96).G > 250 && b.GetPixel(135,107).A == 128, "no displaced blur rectangle");
                Check(preview.Width == 602 && preview.GetPixel(230,65).R == 255 &&
                    preview.GetPixel(531,65).ToArgb() == center.ToArgb(), "raw + composite preview matches export");
                Check(b.GetPixel(190,61).R > 245 && b.GetPixel(270,61).R > 245, "front artwork remains sharp");
            }
            job.Box = new LogoBox { W = 120.0 / 301, H = 60.0 / 213, Blur = false };
            job.Box.X = -83.0 / 301;
            job.Box.Y = -19.0 / 213;
            job.Output = Path.Combine(root, "左上越界.png");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
                Check(b.GetPixel(2, 8).A == 0 && b.GetPixel(22, 8).A == 255 && b.GetPixel(45, 8).A == 0 &&
                    b.GetPixel(22, 44).A == 0, "top left clipping preserves scale and alpha");
            job.Box.X = 285.0 / 301;
            job.Box.Y = 199.0 / 213;
            job.Box.Blur = true;
            job.Output = Path.Combine(root, "右下越界.png");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
                Check(b.GetPixel(300, 212).R == 255 && b.GetPixel(276, 212).R == 0, "bottom right clipping");
            job.Box.X = -1;
            job.Output = Path.Combine(root, "完全越界.png");
            Renderer.Export(job, null, Token);
            using (var b = new Bitmap(job.Output))
                Check(b.GetPixel(300, 212).A == 128 && b.GetPixel(300, 212).R == 0, "offscreen skipped");
        }
    }
}
