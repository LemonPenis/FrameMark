namespace FrameMark
{
    internal sealed class Media
    {
        public string Path;
        public int Width, Height, StreamIndex;
        public double Duration, PixelAspect = 1;
        public bool HasAudio, IsImage;
        public LogoInk Ink;
    }

    internal sealed class ScanFrame
    {
        public int Width, Height;
        public byte[] Rgb;
    }

    internal sealed class LogoHit
    {
        public double X, Y, W, H, Score;
        public string Method;
    }

    internal sealed class LogoInk
    {
        public int X, Y, W, H;
    }

    internal sealed class LogoPlacement
    {
        public int X, Y, W, H;
        public int BlurX, BlurY, BlurW, BlurH;
        public int TargetX, TargetY, TargetW, TargetH;
        public bool SoftCorners;
        public double Spread;
    }

    internal sealed class TailResult
    {
        public TailSignature Signature;
        public double CutAt;
        public bool Confident;
        public string Reason;
    }

    internal sealed class LogoBox
    {
        public double X = 0.76, Y = 0.04, W = 0.20, H = 0.12;
        public bool Blur = true;
        public bool Cover;
        public bool Auto;
        // Preserve the artwork's edge adjustment when converting an
        // automatically positioned box to a manually draggable one.
        public double OffsetX, OffsetY;

        public LogoBox Copy() { return (LogoBox)MemberwiseClone(); }
    }

    internal sealed class RenderJob
    {
        public Media Source, Tail, Logo;
        public int Width, Height;
        public double KeepSeconds;
        public LogoBox Box;
        public LogoBox[] Boxes;
        public string Caption;
        public int CaptionSize = 36;
        public bool HasCaption { get { return !string.IsNullOrWhiteSpace(Caption); } }
        public string Output;
    }
}
