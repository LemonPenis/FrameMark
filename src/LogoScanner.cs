using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace FrameMark
{
    internal static class LogoScanner
    {
        const int LongSide = 640;

        static string Seconds(double value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static List<ScanFrame> Read(Media media, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Probe already accounts for rotation. FFmpeg auto-rotates before scaling.
            double aspect = media.Width * media.PixelAspect / media.Height;
            int w = aspect >= 1 ? LongSide : Math.Max(1, (int)Math.Round(LongSide * aspect));
            int h = aspect <= 1 ? LongSide : Math.Max(1, (int)Math.Round(LongSide / aspect));
            var args = new List<string>();
            string filter = "";
            if (!media.IsImage)
            {
                // Avoid typical five-second end cards and cap decoding even on long recordings.
                double last = Math.Min(14, media.Duration * .7);
                if (media.Duration > 5)
                    last = Math.Min(last, Math.Max(media.Duration * .3, media.Duration - 5.2));
                args.AddRange(new[] { "-skip_frame", "noref", "-threads", "8", "-t", Seconds(last + .25) });
                // Sample before scaling. One decoder pass avoids five independent GOP seeks.
                filter = "setpts=PTS-STARTPTS,select='gte(t,selected_n*" + Seconds(last / 4) + ")',";
            }
            filter += "scale=" + w + ":" + h + ":flags=area,setsar=1,format=rgb24";
            args.AddRange(new[] {
                "-protocol_whitelist", "file,pipe", "-i", media.Path, "-map", "0:" + media.StreamIndex,
                "-filter_threads", "2", "-vf", filter, "-frames:v", media.IsImage ? "1" : "5",
                "-fps_mode", "passthrough", "-threads:v", "1", "-f", "rawvideo", "pipe:1"
            });

            byte[] raw = Cli.Ffmpeg(args.ToArray(), token);
            int size = w * h * 3;
            if (raw.Length == 0 || raw.Length % size != 0)
                throw new InvalidDataException("未读取到完整的 Logo 检测画面。");
            var frames = new List<ScanFrame>(raw.Length / size);
            for (int offset = 0; offset < raw.Length; offset += size)
            {
                token.ThrowIfCancellationRequested();
                byte[] pixels = raw.Length == size ? raw : new byte[size];
                if (raw.Length != size) Buffer.BlockCopy(raw, offset, pixels, 0, size);
                frames.Add(new ScanFrame { Width = w, Height = h, Rgb = pixels });
            }
            return frames;
        }

        public static LogoHit Project(LogoHit hit, Media media, int w, int h)
        {
            if (hit == null) return null;
            var projected = new LogoHit {
                X = hit.X, Y = hit.Y, W = hit.W, H = hit.H, Score = hit.Score, Method = hit.Method
            };
            if (media.IsImage) return projected;

            // Match Renderer.Fit, including overlay's YUV 4:2:0 alignment to even coordinates.
            double aspect = media.Width * media.PixelAspect / media.Height;
            int fw = Math.Max(2, (int)Math.Round(Math.Min(w, h * aspect) / 2) * 2);
            int fh = Math.Max(2, (int)Math.Round(Math.Min(h, w / aspect) / 2) * 2);
            int left = ((w - fw) / 2) & ~1;
            int top = ((h - fh) / 2) & ~1;
            projected.X = (left + hit.X * fw) / w;
            projected.Y = (top + hit.Y * fh) / h;
            projected.W = hit.W * fw / w;
            projected.H = hit.H * fh / h;
            return projected;
        }
    }
}
