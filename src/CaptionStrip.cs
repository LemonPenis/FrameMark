using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace FrameMark
{
    // Render once per job. Only an opaque PNG reaches FFmpeg, so punctuation,
    // line breaks and user-supplied text never enter the filter expression.
    internal sealed class CaptionStrip : IDisposable
    {
        public readonly Media Image;

        public CaptionStrip(RenderJob job)
        {
            if (!job.HasCaption) return;
            int width = job.Source.IsImage ? job.Source.Width : job.Width;
            int height = job.Source.IsImage ? job.Source.Height : job.Height;
            float scale = Math.Min(width,height) / 1080f;
            var layout = new RectangleF(16, 0, width / scale - 32, 0);
            string text = job.Caption.Trim();

            using (var font = new Font("Microsoft YaHei UI", 36, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var family = font.FontFamily)
            using (var format = StringFormat.GenericTypographic)
            using (var ink = new GraphicsPath())
            {
                // A finite width and unbounded height let GDI+ wrap words and
                // CJK text, including explicit newlines, without truncation.
                format.Alignment = StringAlignment.Center;
                format.Trimming = StringTrimming.None;
                int size = Math.Max(12, Math.Min(72, job.CaptionSize));
                while (true)
                {
                    ink.Reset();
                    ink.AddString(text, family, (int)font.Style, size, layout, format);
                    if (ink.PointCount == 0) throw new InvalidDataException("底部小字没有可显示的文字。");
                    var bounds = ink.GetBounds();
                    float band = Math.Max(48, Math.Max(size * 4f / 3, bounds.Height + size * .24f));
                    // A YUV420 overlay must start at an even vertical offset.
                    int pixels = (int)Math.Ceiling(band * scale / 2) * 2;
                    if (pixels <= height / 3 && bounds.Left >= 0 && bounds.Right * scale <= width)
                    {
                        Image = Save(ink, bounds, scale, width, pixels);
                        return;
                    }
                    if (size == 12) throw new InvalidDataException("底部小字占用画面过多，请缩短文字或减少换行。");
                    size = Math.Max(12, size * 9 / 10);
                }
            }
        }

        private static Media Save(GraphicsPath ink, RectangleF bounds, float scale, int width, int height)
        {
            string path = Path.Combine(Path.GetTempPath(), ".framemark-" + Guid.NewGuid().ToString("N") + ".png");
            using (var strip = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(strip))
                {
                    g.Clear(Color.Black);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    // Centre the visible glyphs, including accents and descenders.
                    g.TranslateTransform(0, (height - bounds.Height * scale) / 2 - bounds.Top * scale);
                    g.ScaleTransform(scale, scale);
                    g.FillPath(Brushes.White, ink);
                }
                try { strip.Save(path, ImageFormat.Png); }
                catch { File.Delete(path); throw; }
            }
            return new Media { Path = path, Width = width, Height = height, IsImage = true };
        }

        public void Dispose()
        {
            if (Image != null) File.Delete(Image.Path);
        }
    }
}
