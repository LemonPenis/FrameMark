using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class CaptionRenderChecks
    {
        static readonly CancellationToken Token = CancellationToken.None;

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Caption: " + message);
        }

        static Rectangle WhiteInk(Bitmap b, int offset, int width, int height)
        {
            int l = width, r = -1, t = height, bottom = -1;
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                Color c = b.GetPixel(offset+x, b.Height-height+y);
                if (c.A < 250 || Math.Min(c.R, Math.Min(c.G,c.B)) < 215) continue;
                l = Math.Min(x,l); r = Math.Max(x,r);
                t = Math.Min(y,t); bottom = Math.Max(y,bottom);
            }
            Check(r > l && bottom > t, "white text");
            Check(Math.Abs(l+r+1-width) < 8 && Math.Abs(t+bottom+1-height) < 5, "text centred");
            Check(t > 0 && bottom+1 < height && l > 0 && r+1 < width, "glyphs fit inside strip");
            return Rectangle.FromLTRB(l,t,r+1,bottom+1);
        }

        public static void Run(string root)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "底部小字")).FullName;
            var job = new RenderJob { Source = new Media(), Width = 1080, Height = 1920, Caption = "小字 Test" };
            string path;
            int normal;
            using (var strip = new CaptionStrip(job))
            using (var b = new Bitmap(path = strip.Image.Path))
            {
                Check(b.Width == 1080 && b.Height == 48, "default portrait bar");
                normal = WhiteInk(b,0,b.Width,b.Height).Width;
            }
            Check(!File.Exists(path), "temporary strip released");
            job.CaptionSize = 18;
            using (var strip = new CaptionStrip(job))
            using (var b = new Bitmap(strip.Image.Path))
                Check(b.Height == 48 && WhiteInk(b,0,b.Width,b.Height).Width < normal*.6, "smaller text, same bar");
            job.CaptionSize = 72;
            job.Caption = "Upper line\r\n第二行";
            using (var strip = new CaptionStrip(job))
            using (var b = new Bitmap(strip.Image.Path))
                Check(WhiteInk(b,0,b.Width,b.Height).Height > 120, "explicit line break");
            job.Caption = new string('W', 300);
            using (var strip = new CaptionStrip(job))
                Check(strip.Image.Height > 100 && strip.Image.Height <= 640, "long word wraps and fits");
            job.Caption = string.Join("\n", new string('中', 120).ToCharArray());
            bool tooTall = false;
            try { using (new CaptionStrip(job)) { } }
            catch (InvalidDataException) { tooTall = true; }
            Check(tooTall, "too many explicit lines rejected instead of clipped");

            string source = Path.Combine(dir, "透明.png");
            using (var b = new Bitmap(539,801))
            {
                using (var g = Graphics.FromImage(b)) g.Clear(Color.FromArgb(128,255,0,0));
                b.Save(source, ImageFormat.Png);
            }
            job.Source = Probe.Read(source,Token);
            job.Caption = "  \n ";
            using (var stream = new MemoryStream(Renderer.Preview(job,0,Token)))
            using (var raw = new Bitmap(stream))
                Check(raw.Width == 539 && raw.GetPixel(0,800).A == 128, "empty caption leaves frame alone");
            job.Caption = @"中文 Test 100% : [x]; ' \";
            job.CaptionSize = 36;
            job.Output = Path.Combine(dir, "成图.png");
            Renderer.Export(job,null,Token);
            using (var stream = new MemoryStream(Renderer.Preview(job,0,Token)))
            using (var pair = new Bitmap(stream))
            using (var b = new Bitmap(job.Output))
            {
                Check(b.Width == 539 && b.Height == 801 && b.GetPixel(0,776).A == 128, "odd size and alpha above bar");
                Check(b.GetPixel(0,777).ToArgb() == Color.Black.ToArgb() &&
                    b.GetPixel(538,800).ToArgb() == Color.Black.ToArgb(), "opaque full-width bar");
                Check(pair.Width == 1078 && pair.GetPixel(100,800).A == 128 &&
                    WhiteInk(pair,539,539,24) == WhiteInk(b,0,539,24), "text-only preview matches export");
            }

            string clip = Path.Combine(dir,"主片.mp4"), tail = Path.Combine(dir,"尾版.mp4");
            Cli.Ffmpeg(new[] { "-f","lavfi","-i","color=blue:s=640x360:d=0.6:r=30",
                "-f","lavfi","-i","anullsrc=r=48000:cl=stereo:d=0.6","-c:v","libx264","-c:a","aac",clip },Token);
            Cli.Ffmpeg(new[] { "-f","lavfi","-i","color=yellow:s=640x360:d=0.4:r=30","-c:v","libx264",tail },Token);
            job.Logo = job.Source;
            job.Boxes = new[] { new LogoBox { X=.1,Y=.1,W=.1,H=.2,Blur=false },
                                new LogoBox { X=.8,Y=.1,W=.1,H=.2,Blur=false } };
            job.Source = Probe.Read(clip,Token);
            job.Tail = Probe.Read(tail,Token);
            job.Width = 640; job.Height = 360; job.KeepSeconds = .4;
            job.Output = Path.Combine(dir, "多标加小字.mp4");
            Renderer.Export(job,null,Token);
            var film = Probe.Read(job.Output,Token);
            Check(film.HasAudio && Math.Abs(film.Duration-.8) < .01, "audio and splice duration");
            using (var preview = new MemoryStream(Renderer.Preview(job,.1,Token)))
            using (var pair = new Bitmap(preview))
            using (var stream = new MemoryStream(Renderer.Preview(film,640,360,.33,Token)))
            using (var main = new Bitmap(stream))
            using (var end = new MemoryStream(Renderer.Preview(film,640,360,.6,Token)))
            using (var after = new Bitmap(end))
            {
                Check(pair.Width == 1280 && pair.GetPixel(0,359).B > 220 && pair.GetPixel(640,359).B < 30,
                    "raw and composed video previews");
                Check(main.GetPixel(96,72).R > 90 && main.GetPixel(544,72).R > 90, "multiple logos");
                Check(main.GetPixel(0,359).B < 30 && WhiteInk(main,0,640,16).Width > 40, "text lasts through main");
                Check(after.GetPixel(96,72).G > 225 && after.GetPixel(320,359).G > 225, "clean ending");
            }
        }
    }
}
