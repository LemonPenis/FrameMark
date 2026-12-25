using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class MultiRenderChecks
    {
        static readonly CancellationToken Token = CancellationToken.None;

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Multi-logo: " + message);
        }

        static LogoBox Box(int x, int y, int w, int h, bool cover)
        {
            return new LogoBox { X=x/320.0, Y=y/180.0, W=w/320.0, H=h/180.0, Cover=cover, Blur=true };
        }

        static bool White(Bitmap b, int x, int y)
        {
            Color c = b.GetPixel(x,y);
            return c.R > 220 && c.G > 220 && c.B > 220 && c.A > 245;
        }

        static void CheckFrame(Bitmap b, int offset)
        {
            Check(White(b,offset+22,43) && White(b,offset+142,94) && White(b,offset+315,163),
                "three differently sized marks including a clipped one");
            Check(b.GetPixel(offset+47,43).R < 50 && b.GetPixel(offset+161,94).R < 50,
                "old marks repaired behind transparent gaps");
            Check(b.GetPixel(offset+98,33).B > 200 && b.GetPixel(offset+98,33).R < 40,
                "no displaced patch");
        }

        public static void Run(string root)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root,"多标渲染")).FullName;
            var artwork = Path.Combine(dir,"双柱.png");
            var source = Path.Combine(dir,"两处旧标.png");
            using (var b = new Bitmap(48,32))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.FillRectangle(Brushes.White,8,8,8,16);
                    g.FillRectangle(Brushes.White,32,8,8,16);
                }
                b.Save(artwork,ImageFormat.Png);
            }
            using (var b = new Bitmap(320,180))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Blue);
                    g.FillRectangle(Brushes.Red,27,23,40,40);
                    g.FillRectangle(Brushes.Red,147,80,28,28);
                }
                b.SetPixel(77,151,Color.FromArgb(125,65,50,35));
                b.Save(source,ImageFormat.Png);
            }

            var boxes = new[] { Box(27,23,40,40,true), Box(147,80,28,28,true), Box(309,151,48,24,false) };
            var job = new RenderJob {
                Source=Probe.Read(source,Token), Logo=Probe.Read(artwork,Token), Width=320, Height=180,
                Boxes=boxes, Output=Path.Combine(dir,"三个标.png")
            };
            job.Logo.Ink = new LogoInk { X=8,Y=8,W=32,H=16 };
            Renderer.Export(job,null,Token);
            using (var b = new Bitmap(job.Output))
            using (var stream = new MemoryStream(Renderer.Preview(job,0,Token)))
            using (var pair = new Bitmap(stream))
            {
                Check(pair.Width == 640 && pair.GetPixel(47,43).R == 255, "clean half of preview");
                CheckFrame(b,0);
                CheckFrame(pair,320);
                Check(b.GetPixel(77,151).A == 125, "original alpha preserved");
            }

            // The second mark's gap lies over the first mark's solid right
            // stroke. Its background repair must leave that stroke intact.
            var one = Box(104,78,64,32,false);
            one.Blur = false;
            var off = Box(-190,8,64,32,false);
            job.Boxes = new[] { off, one, boxes[1] };
            var all = LogoGeometry.All(job);
            Check(all.Length == 3 && all[0] == null && all[1].X == 104 && all[2].TargetW == 28,
                "slot order survives clipping");
            job.Output=Path.Combine(dir,"重叠.png");
            Renderer.Export(job,null,Token);
            using (var b = new Bitmap(job.Output))
            using (var stream = new MemoryStream(Renderer.Preview(job,0,Token)))
            using (var pair = new Bitmap(stream))
            {
                Check(White(b,161,94) && White(b,181,94) && White(pair,481,94), "overlap and hidden first mark");
                Check(b.GetPixel(47,43).R == 255, "no unintended first mark");
            }
            job.Boxes = new[] { off,off };
            using (var stream = new MemoryStream(Renderer.Preview(job,0,Token)))
            using (var b = new Bitmap(stream))
                Check(b.Width == 320 && b.GetPixel(161,94).R == 255, "no visible marks returns unpaired preview");

            var clip = Path.Combine(dir,"正片.mp4");
            var tail = Path.Combine(dir,"尾版.mp4");
            Cli.Ffmpeg(new[] { "-loop","1","-i",source,"-f","lavfi","-i","anullsrc=r=48000:cl=stereo",
                "-t","0.6","-r","30","-pix_fmt","yuv420p","-c:v","libx264","-c:a","aac",clip },Token);
            Cli.Ffmpeg(new[] { "-f","lavfi","-i","color=yellow:s=320x180:d=0.4:r=30","-c:v","libx264",tail },Token);
            job.Source=Probe.Read(clip,Token);
            job.Tail=Probe.Read(tail,Token);
            job.KeepSeconds=.4;
            job.Boxes=boxes;
            job.Output=Path.Combine(dir,"多标成片.mp4");
            Renderer.Export(job,null,Token);
            var result=Probe.Read(job.Output,Token);
            Check(result.HasAudio && Math.Abs(result.Duration-.8)<.01, "one audio stream and single tail");
            using (var preview = new MemoryStream(Renderer.Preview(job,.2,Token)))
            using (var pair = new Bitmap(preview))
            using (var film = new MemoryStream(Renderer.Preview(result,320,180,.3,Token)))
            using (var b = new Bitmap(film))
            using (var ending = new MemoryStream(Renderer.Preview(result,320,180,.6,Token)))
            using (var after = new Bitmap(ending))
            {
                CheckFrame(pair,320);
                CheckFrame(b,0);
                Check(after.GetPixel(22,43).B < 25 && after.GetPixel(142,94).B < 25 &&
                    after.GetPixel(315,163).B < 25 && after.GetPixel(22,43).G > 230, "clean ending");
            }
        }
    }
}
