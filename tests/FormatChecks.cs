using System;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class FormatChecks
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Format: " + message);
        }

        static void TestRatio(int width, int height, Shape expected, double pixelAspect = 1)
        {
            var media = new Media { Width = width, Height = height, PixelAspect = pixelAspect };
            Check(Layout.Type(media) == expected, "classification " + width + " × " + height);
        }

        public static void Run(string root)
        {
            TestRatio(720, 1000, Shape.FourFive);
            TestRatio(880, 1000, Shape.FourFive);
            TestRatio(719, 1000, Shape.Tall);
            TestRatio(881, 1000, Shape.Tall);
            TestRatio(1080, 1350, Shape.FourFive);
            TestRatio(720, 720, Shape.FourFive, .8);
            TestRatio(1080, 1920, Shape.Tall);
            TestRatio(1080, 1080, Shape.Square);
            TestRatio(1920, 1080, Shape.Wide);
            var tails = new Media[Layout.Count];
            tails[(int)Shape.Tall] = new Media { Width = 1080, Height = 1920 };
            var item = new Item { Source = new Media { Width = 801, Height = 1001, IsImage = true },
                Box = Layout.Initial(Shape.FourFive) };
            var picture = item.Plan(null,tails);
            Check(picture.Width == 801 && picture.Height == 1001 && picture.Tail == null, "original still size");

            var token = CancellationToken.None;
            string dir = Directory.CreateDirectory(Path.Combine(root, "四比五")).FullName;
            string red = Path.Combine(dir, "正片 3x4.mp4"), blue = Path.Combine(dir,"尾版 4x5.mp4");
            Cli.Ffmpeg(new[] { "-f","lavfi","-i","color=red:s=180x240:d=0.4:r=30","-c:v","libx264",red },token);
            Cli.Ffmpeg(new[] { "-f","lavfi","-i","color=blue:s=192x240:d=0.4:r=30","-c:v","libx264",blue },token);
            item.Source = Probe.Read(red,token);
            Check(item.Kind == Shape.FourFive && item.Plan(null,tails).Tail == null, "no 9:16 fallback");
            var tail = Probe.Read(blue,token);
            tails[(int)Layout.Type(tail)] = tail;
            item.Override = Shape.Tall;
            Check(item.H == 1920 && item.Plan(null,tails).Tail == tails[(int)Shape.Tall], "manual switch to 9:16");
            item.Override = null;
            var plan = item.Plan(null,tails);
            Check(plan.Width == 1080 && plan.Height == 1350 && plan.Tail == tail, "correct auto slot");
            plan.Output = Path.Combine(dir,"输出.mp4");
            Renderer.Export(plan,null,token);
            var exported = Probe.Read(plan.Output,token);
            Check(exported.Width == 1080 && exported.Height == 1350 && Math.Abs(exported.Duration-.8) < .01, "actual size and length");
            var pixels = Cli.Ffmpeg(new[] { "-i",plan.Output,"-vf","fps=5,scale=2:2,format=rgb24",
                "-frames:v","4","-f","rawvideo","pipe:1" },token);
            Check(pixels.Length == 48 && pixels[0] > 220 && pixels[2] < 20 &&
                pixels[36] < 20 && pixels[38] > 220, "red body and blue tail");
        }
    }
}
