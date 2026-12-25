using System;
using System.Globalization;
using System.Threading;

namespace FrameMark
{
    internal static class TailDetector
    {
        private const int Rate = 30;
        private const int FrameBytes = 48 * 32 * 3;

        public static TailResult Detect(Media media, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (media.IsImage || media.Duration < 3.5)
                return new TailResult { Reason = "素材太短，保留原片" };

            // A whole-second seek and round-down keep cuts on the export frame grid.
            double start = Math.Max(0, Math.Floor(media.Duration - 10));
            byte[] frames = Cli.Ffmpeg(new[] {
                "-ss", start.ToString(CultureInfo.InvariantCulture),
                "-protocol_whitelist", "file,pipe", "-i", media.Path,
                "-map", "0:" + media.StreamIndex, "-t", "11",
                "-vf", "fps=30:start_time=0:round=down,scale=48:32:flags=area,format=rgb24",
                "-threads:v", "1", "-f", "rawvideo", "pipe:1"
            }, token);
            int count = frames.Length / FrameBytes;
            if (count < 3 * Rate || Math.Abs(start + (double)count / Rate - media.Duration) > .25)
                return new TailResult { Reason = "片尾时长异常，请手动检查" };

            var step = new double[count];
            for (int i = 1; i < count; i++)
                step[i] = Difference(frames, i - 1, i);

            // A scene change alone is not evidence of an end card. Require a new
            // sustained image, motion before the cut and a plausible card length.
            int first = Math.Max(Rate, count - 8 * Rate);
            int last = count - 2 * Rate;
            TailResult best = null;
            double bestScore = 0;
            for (int i = first; i <= last; i++)
            {
                token.ThrowIfCancellationRequested();
                if (step[i] < 14 || step[i] <= step[i - 1] || step[i] < step[i + 1]) continue;
                double baseline = 0;
                for (int j = 1; j <= 8; j++)
                    baseline += step[i - j] + step[i + j];
                baseline /= 16;
                if (step[i] < baseline * 3) continue;

                double seconds = (count - i) / (double)Rate;
                double distance = Math.Abs(seconds - 5);
                double change = Difference(frames, i - 1, i + 12);
                if (change < 14) continue; // A flash returning to the same shot.

                // Compare with a fixed reference rather than adjacent frames so that
                // slow pans and dissolves are not classified as a stationary picture.
                double peak = 0;
                for (int j = i; j < count; j += 4)
                    peak = Math.Max(peak, Difference(frames, i + 12, j));
                double motion = 0;
                for (int j = 1; j <= 5; j++)
                    motion += Difference(frames, i - 1, i - 1 - j * 5) / 5;

                bool stable = peak <= 6;
                bool certain = stable && distance <= 1.5 && motion >= 6 &&
                    step[i] >= Math.Max(22, 5 * baseline) &&
                    Math.Max(step[i - 1], step[i + 1]) < step[i] * .4;
                double score = (certain ? 1000 : 0) + (stable ? 100 : 0)
                    + Math.Min(step[i], 60) - distance * 10;
                if (score <= bestScore) continue;
                bestScore = score;
                best = new TailResult {
                    CutAt = start + (double)i / Rate, Confident = certain,
                    Reason = certain ? "检测到明显切换和静止尾版" :
                        stable ? "疑似静止尾版，请确认" : "片尾有转场，请确认是否为尾版"
                };
            }
            if (best != null)
            {
                int cut = (int)Math.Round((best.CutAt - start) * Rate);
                best.Signature = TailMatcher.Capture(frames, cut);
                return best;
            }

            // A gradual transition into a long hold only provides a review point.
            int hold = count - 1;
            while (hold > first && Difference(frames, hold - 1, count - 1) < 4) hold--;
            if (hold > first && hold <= last && Difference(frames, hold - 15, count - 1) >= 22)
                return new TailResult {
                    CutAt = start + (double)(hold - 15) / Rate,
                    Signature = TailMatcher.Capture(frames, hold - 15),
                    Reason = "片尾逐渐静止，请确认裁剪点"
                };
            return new TailResult { Reason = "未发现明显尾版，保留原片" };
        }

        // Mean absolute RGB distance in 8-bit levels, including changes of hue.
        private static double Difference(byte[] frames, int a, int b)
        {
            int sum = 0, left = a * FrameBytes, right = b * FrameBytes;
            for (int i = 0; i < FrameBytes; i++)
                sum += Math.Abs(frames[left + i] - frames[right + i]);
            return (double)sum / FrameBytes;
        }
    }
}
