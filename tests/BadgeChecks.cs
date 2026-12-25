using System;
using System.Collections.Generic;
using System.Threading;

namespace FrameMark
{
    internal static class BadgeChecks
    {
        static ScanFrame Frame(int shade)
        {
            var frame = new ScanFrame { Width = 640, Height = 360, Rgb = new byte[640*360*3] };
            for (int i = 0; i < frame.Rgb.Length; i++) frame.Rgb[i] = (byte)shade;
            return frame;
        }

        static void Mark(ScanFrame frame, int left, int top)
        {
            for (int y = 0; y < 28; y++)
            for (int x = 0; x < 76; x++)
            {
                int i = 3*((top+y)*frame.Width+left+x);
                bool ink = x >= 5 && x < 71 && x%10 < 5 && y >= 6 && y < 22;
                frame.Rgb[i] = (byte)(ink ? 15 : 255);
                frame.Rgb[i+1] = (byte)(ink ? 20 : 240);
                frame.Rgb[i+2] = (byte)(ink ? 40 : 210);
            }
        }

        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("Badge detection failed: " + label);
        }

        static void Location(LogoHit hit, string method, int left, int top)
        {
            Check(hit != null && hit.Method == method && hit.Score > 0 && hit.Score <= 1 &&
                Math.Abs(hit.X*640-left) <= 4 && Math.Abs(hit.Y*360-top) <= 4 &&
                Math.Abs((hit.X+hit.W)*640-left-76) <= 4 &&
                Math.Abs((hit.Y+hit.H)*360-top-28) <= 4, method);
        }

        public static void Run(string directory)
        {
            var token = CancellationToken.None;
            var still = Frame(22);
            var picture = new List<ScanFrame> { still };
            Check(BadgeDetector.Find(picture,token) == null, "empty image");
            Check(LogoFinder.Match(picture,null,token)==null, "blank head");
            var training = Frame(22);
            Mark(training, 230, 35);
            var learned = new MarkMatcher(training).Learn(230,35,76,28);
            var other = Frame(65);
            Mark(other, 284, 286);
            var actual = LogoFinder.Match(new List<ScanFrame> { still,other },new[] { learned },token);
            Location(actual, "相似旧标",284,286);
            Mark(still,260,18);
            Check(BadgeDetector.Find(picture,token) == null, "central title");
            Mark(still,544,18);
            Location(BadgeDetector.Find(picture,token), "图像定位", 544,18);
            Mark(still,20,18);
            Check(BadgeDetector.Find(picture,token) == null, "ambiguous corners");

            var movie = new List<ScanFrame>();
            for (int i = 0; i < 5; i++)
            {
                var frame = Frame(12+39*i);
                Mark(frame, 16, 312);
                Mark(frame, 540-12*i, 18);
                movie.Add(frame);
            }
            Location(BadgeDetector.Find(movie,token), "多帧定位", 16,312);
            var strip = Frame(22);
            for (int i = 0; i < 7; i++) Mark(strip,16+i*80,16);
            Check(BadgeDetector.Find(new List<ScanFrame>{strip},token) == null, "banner");
        }
    }
}
