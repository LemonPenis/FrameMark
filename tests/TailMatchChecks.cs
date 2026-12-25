using System;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class TailMatchChecks
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new Exception("Tail matching: " + message);
        }

        static TailResult Card(int frames, int shift, bool moving, int variant)
        {
            var data = new byte[frames*48*32*3];
            int pos = 0;
            for (int t = 0; t < frames; t++)
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 48; x++)
                    {
                        int k = moving ? ((t+shift)/10)%10 : 0;
                        int c = (x >= 5+k && x < 28+k && y >= 7 && y < 22) ? 200 : 24;
                        if (variant == 1 && x >= 30 && x < 36 && y >= 12 && y < 18) c = 180;
                        if (variant == 2 && t < frames - 42) c = 255 - c;
                        if (variant == 3) c = Math.Max(0, c - t*4);
                        if (variant == 4 && t >= frames - 24) c = 255 - c;
                        data[pos++] = (byte)c;
                        data[pos++] = (byte)c;
                        data[pos++] = (byte)(c/2);
                    }
            return new TailResult { CutAt = 3, Signature = TailMatcher.Capture(data,0) };
        }

        public static TailSignature Sample() { return Card(150,0,false,0).Signature; }

        static TailResult Encoded(string folder, int body, int quality)
        {
            string path = Path.Combine(folder,"组合 " + body + ".mp4");
            string graph = "color=black:s=192x128:r=30:d=" + body + "[a];" +
                "testsrc2=s=192x128:r=30:d=5[b];[a][b]concat=n=2:v=1:a=0";
            Cli.Ffmpeg(new[] { "-f","lavfi","-i",graph,"-c:v","libx264","-threads:v","1",
                "-preset","veryfast","-crf",quality.ToString(),path },CancellationToken.None);
            return TailDetector.Detect(new Media { Path=path, Duration=body+5 }, CancellationToken.None);
        }

        public static void Run(string root)
        {
            var still = Card(150,0,false,0);
            var other = Card(144,0,false,0);
            other.CutAt = 17;
            Check(TailMatcher.Matches(still,other), "same still with different cut times");
            Check(!TailMatcher.Matches(still,Card(150,0,false,1)), "different detail on same background");
            Check(!TailMatcher.Matches(still,Card(150,0,false,2)), "shared last image only");
            Check(!TailMatcher.Matches(still,Card(150,0,false,4)), "common intro, different final card");
            Check(!TailMatcher.Matches(still,Card(90,0,false,0)), "disproportionately short candidate");
            Check(!TailMatcher.Matches(still,null) && !TailMatcher.Matches(still,new TailResult()), "missing signatures");
            var fade = Card(150,0,false,3);
            Check(!TailMatcher.Matches(fade,fade), "black hold and fade");
            Check(TailMatcher.Capture(new byte[150*48*32*3],0) == null, "empty frames");
            var motion = Card(150,0,true,0);
            var shifted = Card(144,1,true,0);
            Check(TailMatcher.Matches(motion,shifted) && TailMatcher.Matches(shifted,motion), "animation offset, both directions");
            Check(!TailMatcher.Matches(motion,still), "different animation");
            string folder = Directory.CreateDirectory(Path.Combine(root,"同款尾版")).FullName;
            var first = Encoded(folder,3,16);
            var second = Encoded(folder,7,29);
            Check(!first.Confident && !second.Confident && Math.Abs(first.CutAt-3) < .04 &&
                Math.Abs(second.CutAt-7) < .04 && TailMatcher.Matches(first,second), "compressed animations with independent cuts");
        }
    }
}
