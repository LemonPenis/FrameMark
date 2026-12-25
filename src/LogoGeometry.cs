using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FrameMark
{
    internal static class LogoGeometry
    {
        // Alpha is measured in the decoded preview and projected outwards to original pixels.
        public static LogoInk Measure(BitmapSource pixels, int width, int height)
        {
            if (pixels.Format != PixelFormats.Bgra32)
                pixels = new FormatConvertedBitmap(pixels, PixelFormats.Bgra32, null, 0);
            int w = pixels.PixelWidth, h = pixels.PixelHeight;
            byte[] data = new byte[w*h*4];
            pixels.CopyPixels(data, w*4, 0);
            int l = w, t = h, r = 0, b = 0;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (data[(y*w+x)*4+3] < 12) continue;
                l = Math.Min(l,x); t = Math.Min(t,y);
                r = Math.Max(r,x+1); b = Math.Max(b,y+1);
            }
            if (l >= r || t >= b) throw new InvalidDataException("这张 Logo 几乎完全透明，请选择可见的图片。");
            int left = (int)Math.Floor(l * (double)width/w), top = (int)Math.Floor(t * (double)height/h);
            return new LogoInk { X = left, Y = top, W = (int)Math.Ceiling(r * (double)width/w) - left,
                H = (int)Math.Ceiling(b * (double)height/h) - top };
        }

        // Preserve the slot indices in the editor even if one logo has been
        // dragged completely outside the canvas.
        public static LogoPlacement[] All(RenderJob job)
        {
            if (job.Boxes == null) return new[] { For(job) };
            return Array.ConvertAll(job.Boxes, box => Place(job,box));
        }

        public static LogoPlacement For(RenderJob job)
        {
            return Place(job,job.Box ?? new LogoBox());
        }

        private static LogoPlacement Place(RenderJob job, LogoBox box)
        {
            if (job.Logo == null || box == null) return null;
            var ink = job.Logo.Ink;
            int iw = ink == null ? job.Logo.Width : ink.W, ih = ink == null ? job.Logo.Height : ink.H;
            int width = job.Source.IsImage ? job.Source.Width : job.Width;
            int height = job.Source.IsImage ? job.Source.Height : job.Height;
            double bw = box.W * width, bh = box.H * height;
            double scale = box.Cover ? 1.12 * Math.Max(bw / iw, bh / ih) : Math.Min(bw / iw, bh / ih);
            // For very different proportions the mask takes care of exposed
            // corners, so a wide mark need not span an entire column of text.
            if (box.Cover && box.Blur)
                scale = Math.Min(scale, 1.20 * Math.Sqrt((bw / iw) * (bh / ih)));
            // Limit pathological panoramic imports without changing the aspect ratio.
            scale = Math.Min(scale, 2.0 * Math.Max(width,height) / Math.Max(iw,ih));
            int w = Math.Max(1,(int)Math.Round(iw*scale)), h = Math.Max(1,(int)Math.Round(ih*scale));
            int x = (int)Math.Round((box.X+box.OffsetX)*width + (bw-w)/2);
            int y = (int)Math.Round((box.Y+box.OffsetY)*height + (bh-h)/2);
            if (box.Auto)
            {
                // Allow slight edge bleed, but keep lettering visible when a wide
                // wordmark replaces a square icon in the corner.
                int bleedX = (int)Math.Round(w*.045), bleedY=(int)Math.Round(h*.025);
                if (w <= width+2*bleedX) x=Math.Max(-bleedX,Math.Min(width-w+bleedX,x));
                if (h <= height+2*bleedY) y=Math.Max(-bleedY,Math.Min(height-h+bleedY,y));
            }
            if (x >= width || y >= height || x+w <= 0 || y+h <= 0) return null;
            var p = new LogoPlacement { X = x, Y = y, W = w, H = h };
            if (!box.Blur) return p;
            // A badge flush with the top has no room to move upwards. Widen
            // the feather there to cover the old corners behind transparent ink.
            p.Spread = box.Cover ? (y < h*.04 ? .13 : .055) : .04;
            int pad = Math.Max(2,(int)Math.Ceiling(Math.Min(w,h)*(2.6*p.Spread+.08)));
            int x1 = Math.Max(0, x-pad), y1 = Math.Max(0, y-pad);
            int x2 = Math.Min(width, x+w+pad), y2 = Math.Min(height, y+h+pad);
            if (box.Cover)
            {
                // The control box describes the old badge, independently of the
                // replacement's alpha and the edge bleed allowed for its lettering.
                double cx = (box.X+box.W*.5)*width;
                double cy = (box.Y+box.H*.5)*height;
                if (box.Auto)
                {
                    bw /= 1.06;
                    bh /= 1.06;
                    cy += bh*.05;
                }
                p.TargetW = Math.Max(1,(int)Math.Ceiling(bw));
                p.TargetH = Math.Max(1,(int)Math.Ceiling(bh));
                // Wide detected wordmarks often sit on top of live text. Fade
                // the corners earlier there than for app icons or explicit boxes.
                p.SoftCorners = box.Auto && bw > bh*1.25;
                p.TargetX = (int)Math.Round(cx - bw*.5);
                p.TargetY = (int)Math.Round(cy - bh*.5);
                int margin = Math.Max(5,(int)Math.Ceiling(Math.Max(bw,bh)*.16));
                x1 = Math.Max(0,Math.Min(x1,p.TargetX-margin));
                y1 = Math.Max(0,Math.Min(y1,p.TargetY-margin));
                x2 = Math.Min(width,Math.Max(x2,p.TargetX+p.TargetW+margin));
                y2 = Math.Min(height,Math.Max(y2,p.TargetY+p.TargetH+margin));
            }
            if (!job.Source.IsImage)
            {
                x1 &= ~1; y1 &= ~1;
                x2 = (x2+1) & ~1; y2 = (y2+1) & ~1;
            }
            if (x2 > x1 && y2 > y1)
            {
                p.BlurX = x1; p.BlurY = y1;
                p.BlurW = x2-x1; p.BlurH = y2-y1;
            }
            return p;
        }
    }
}
