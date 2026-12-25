using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class IconBuilder
{
    // The coordinates and palette match the 36-unit mark in Main.xaml.
    private static byte[] Draw(int size)
    {
        using (var image = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(image))
        using (var background = new SolidBrush(Color.FromArgb(0x63, 0xE3, 0xC2)))
        using (var symbol = new SolidBrush(Color.FromArgb(0x0F, 0x29, 0x27)))
        using (var pen = new Pen(symbol, size <= 20 ? 3.1f : 2.6f))
        using (var square = new GraphicsPath())
        using (var bytes = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(size / 36f, size / 36f);
            square.AddArc(0, 0, 20, 20, 180, 90);
            square.AddArc(16, 0, 20, 20, 270, 90);
            square.AddArc(16, 16, 20, 20, 0, 90);
            square.AddArc(0, 16, 20, 20, 90, 90);
            square.CloseFigure();
            g.FillPath(background, square);
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen, new[] { new Point(8, 16), new Point(8, 9), new Point(15, 9) });
            g.DrawLines(pen, new[] { new Point(21, 9), new Point(28, 9), new Point(28, 16) });
            g.DrawLines(pen, new[] { new Point(28, 21), new Point(28, 28), new Point(21, 28) });
            g.DrawLines(pen, new[] { new Point(15, 28), new Point(8, 28), new Point(8, 21) });
            g.FillPolygon(symbol, new[] { new PointF(15, 12.5f), new PointF(24, 18.5f), new PointF(15, 24.5f) });
            image.Save(bytes, ImageFormat.Png);
            return bytes.ToArray();
        }
    }

    private static void Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var frames = Array.ConvertAll(sizes, Draw);
        using (var file = new BinaryWriter(File.Create(args[0])))
        {
            file.Write((ushort)0);
            file.Write((ushort)1);
            file.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; ++i)
            {
                byte dimension = sizes[i] == 256 ? (byte)0 : (byte)sizes[i];
                file.Write(dimension);
                file.Write(dimension);
                file.Write((ushort)0);
                file.Write((ushort)1);
                file.Write((ushort)32);
                file.Write(frames[i].Length);
                file.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var frame in frames) file.Write(frame);
        }
    }
}
