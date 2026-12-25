using System;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class TailChecks
    {
        public static void Run(string directory)
        {
            Directory.CreateDirectory(directory);
            const string moving = "testsrc2=s=160x90:r=30:d=";
            const string still = "color=0x1944AA:s=160x90:r=30:d=";
            const string join = "[b];[a][b]concat=n=2:v=1:a=0";
            Check(directory, "切换", moving + "11.4[a];" + still + "5" + join,
                16.4, 11.4, true);
            Check(directory, "低帧率", "testsrc2=s=160x90:r=24:d=8.125[a];" +
                "color=navy:s=160x90:r=24:d=5" + join, 13.125, 8.1, true);
            Check(directory, "连续", moving + "13", 13, 0, false);
            Check(directory, "静态", still + "12", 12, 0, false);
            Check(directory, "双静态", "color=red:s=160x90:r=30:d=5[a];" + still + "5" + join,
                10, 5, false);
            Check(directory, "动态转场", moving + "7[a];" + moving + "5,negate" + join,
                12, 7, false);
            Check(directory, "淡出", moving + "11,fade=t=out:st=5.5:d=0.5", 11, 5.5, false);
            Check(directory, "短片", moving + "2", 2, 0, false);
            Check(directory, "短尾", moving + "6[a];" + still + "2.5" + join,
                8.5, 6, false);
        }

        private static void Check(string directory, string name, string filter,
            double duration, double cut, bool confident)
        {
            string path = Path.Combine(directory, "片尾 " + name + ".mp4");
            Cli.Ffmpeg(new[] { "-f", "lavfi", "-i", filter, "-c:v", "libx264",
                "-threads:v", "1", "-preset", "ultrafast", "-pix_fmt", "yuv420p", path
            }, CancellationToken.None);
            var media = new Media { Path = path, Duration = duration };
            TailResult result = TailDetector.Detect(media, CancellationToken.None);
            if (result.Confident != confident || Math.Abs(result.CutAt - cut) > (confident ? .001 : .05) ||
                String.IsNullOrEmpty(result.Reason))
                throw new Exception(name + " 裁剪点 " + result.CutAt + " / " + result.Reason);
        }
    }
}
