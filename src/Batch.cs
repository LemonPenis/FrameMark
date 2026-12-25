using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;

namespace FrameMark
{
    internal enum Shape { Wide, Tall, Square, FourFive }
    internal enum TrimMode { Auto, Keep, Fixed }

    internal static class Layout
    {
        public static readonly string[] Names = { "横屏", "竖屏", "方屏", "4:5" };
        public static int Count { get { return Names.Length; } }
        public static int Width(Shape shape) { return shape == Shape.Wide ? 1920 : 1080; }
        public static int Height(Shape shape)
        {
            if (shape == Shape.FourFive) return 1350;
            return shape == Shape.Tall ? 1920 : 1080;
        }
        public static string SizeText(Shape shape) { return Width(shape) + " × " + Height(shape); }

        public static Shape Type(Media media)
        {
            double r = media.Width * (media.IsImage ? 1.0 : media.PixelAspect) / media.Height;
            if (Math.Abs(r - 1) <= 0.01) return Shape.Square;
            // A ±10% band around 4:5 keeps common phone footage in the 9:16 slot.
            if (r >= .72 && r <= .88) return Shape.FourFive;
            return r > 1 ? Shape.Wide : Shape.Tall;
        }

        public static string Time(double seconds)
        {
            var span = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, seconds) * 100) * 10);
            return ((int)span.TotalMinutes).ToString("00") + ":" + span.Seconds.ToString("00") + "." + (span.Milliseconds / 10).ToString("00");
        }

        public static LogoBox Initial(Shape shape)
        {
            var b = new LogoBox();
            if (shape == Shape.Wide) b.H = .17;
            if (shape == Shape.Tall) { b.W = .28; b.X = .68; b.H = .09; }
            if (shape == Shape.FourFive) { b.W = .23; b.X = .73; b.H = .105; }
            return b;
        }

        public static double Limit(double n, double min, double max)
        {
            return Math.Max(min, Math.Min(n, max));
        }

        public static LogoBox Resolve(Item item, LogoBox fallback)
        {
            return Resolve(item, fallback, item.Found);
        }

        public static LogoBox Resolve(Item item, LogoBox fallback, LogoHit sourceHit)
        {
            LogoHit hit = LogoScanner.Project(sourceHit, item.Source, item.W, item.H);
            if (hit == null) return fallback.Copy();
            // A slight upward offset lets the wider lower section of a wordmark
            // hide the old badge. Do not clamp it back into the picture.
            var b = new LogoBox { X=hit.X-.03*hit.W, Y=hit.Y-.08*hit.H,
                W=hit.W*1.06, H=hit.H*1.06, Cover=true, Auto=true, Blur=fallback.Blur };
            Constrain(b);
            return b;
        }

        public static void Constrain(LogoBox b)
        {
            b.W = Limit(b.W, .005, 2);
            b.H = Limit(b.H, .005, 2);
            // Leave a draggable strip on-screen while allowing overflow at every edge.
            b.X = Limit(b.X, -.90*b.W, 1-.10*b.W);
            b.Y = Limit(b.Y, -.90*b.H, 1-.10*b.H);
        }
    }

    internal sealed class LogoTarget
    {
        public LogoHit Hit;
        public LogoBox Box = new LogoBox();
        public bool Manual;
    }

    internal sealed class Item : INotifyPropertyChanged
    {
        public Media Source;
        public const int MarkLimit = 3;
        public readonly List<LogoTarget> Marks = new List<LogoTarget> { new LogoTarget() };
        public readonly List<LogoHit> Ignored = new List<LogoHit>();
        public LogoHit[] Detected = new LogoHit[0];
        public int ActiveMark;
        public LogoTarget SelectedMark { get { return Marks[ActiveMark]; } }
        public LogoBox Box { get { return SelectedMark.Box; } set { SelectedMark.Box=value; } }
        public LogoHit Found { get { return SelectedMark.Hit; } set { SelectedMark.Hit=value; } }
        public bool ManualBox { get { return SelectedMark.Manual; } set { SelectedMark.Manual=value; } }
        public bool UseDefault { get { return Marks.Count==1 && !ManualBox && Found==null && Ignored.Count==0; } }
        public bool Analyzed, ScanError;
        public string Placement
        {
            get {
                if (!Valid) return "";
                if (Marks.Count > 1) return Marks.Count + " 个标";
                if (ManualBox) return "手调";
                if (Found != null) return "已定位";
                return ScanError ? "识别失败" : Analyzed ? "默认" : "待识别";
            }
        }
        public Brush PlacementColor { get { return ScanError ? Brushes.SandyBrown : Marks.Count>1 || (Found != null && !ManualBox) ? Brushes.MediumAquamarine : Brushes.LightSlateGray; } }
        public TailResult Detection;
        public Shape? Override;
        public double? ManualKeep;
        public double Cursor;
        public string Status, Details;
        public bool Failed, Checking;
        public TrimMode Mode;
        public double FixedSeconds;
        public bool HasTail;
        public string Path { get; set; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public bool Valid { get { return Source != null; } }
        public bool Picture { get { return Valid && Source.IsImage; } }
        public Shape Kind { get { return Override ?? Layout.Type(Source); } }
        public int W { get { return Picture ? Source.Width : Layout.Width(Kind); } }
        public int H { get { return Picture ? Source.Height : Layout.Height(Kind); } }
        public string Glyph { get { return Picture ? "\uEB9F" : "\uE714"; } }
        public string Tip { get { return Path + (String.IsNullOrEmpty(Details) ? "" : "\n" + Details); } }
        public string Info
        {
            get
            {
                if (!Valid) return "无法读取";
                string time = Source.Duration < 1 ? Source.Duration.ToString("0.##") + " 秒" : Layout.Time(Source.Duration).Split('.')[0];
                return Source.Width + " × " + Source.Height + (Picture ? "  ·  图片" : "  ·  " + time);
            }
        }

        // Never remove the ending on an automatic decision with no replacement.
        public double Keep
        {
            get
            {
                if (!Valid || Picture) return 0;
                double d = Source.Duration;
                if (ManualKeep.HasValue) return ManualKeep.Value;
                if (Mode == TrimMode.Fixed && FixedSeconds > 0 && d - FixedSeconds >= .1) return d - FixedSeconds;
                if (Mode == TrimMode.Auto && HasTail && Detection != null && Detection.Confident && Detection.CutAt > 0 && Detection.CutAt < d)
                    return Detection.CutAt;
                return d;
            }
        }

        public bool Review
        {
            get {
                return Valid && !Picture && !ManualKeep.HasValue &&
                    ((Mode == TrimMode.Auto && Detection != null && Detection.CutAt > 0 && !Detection.Confident)
                    || (Mode == TrimMode.Fixed && Source.Duration - FixedSeconds < .1));
            }
        }
        public string State
        {
            get
            {
                if (!String.IsNullOrEmpty(Status)) return Status;
                if (!Valid) return "读取失败";
                if (Picture) return "仅加 Logo";
                if (Review) return Mode == TrimMode.Fixed ? "过短 · 未裁" : "待确认";
                if (Keep < Source.Duration) return "裁 " + (Source.Duration - Keep).ToString("0.##") + " 秒";
                if (Mode == TrimMode.Auto && Detection == null && !ManualKeep.HasValue) return Checking ? "检查中" : "未检查";
                return HasTail ? "直接接尾" : "未配尾版";
            }
        }
        public Brush Tint
        {
            get
            {
                if (Failed) return Brushes.LightSalmon;
                if (Review && String.IsNullOrEmpty(Status)) return Brushes.SandyBrown;
                return !String.IsNullOrEmpty(Status) || (Valid && Keep < Source.Duration) ? Brushes.MediumAquamarine : Brushes.LightSlateGray;
            }
        }
        bool enabled;
        public bool Enabled
        {
            get { return enabled; }
            set { if (value == enabled) return; enabled = value; Changed("Enabled"); }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public void Changed(string name = "")
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
        public void Edit()
        {
            if (Valid) { Failed = false; Status = Details = null; }
            Changed();
        }
        public RenderJob Plan(Media logo, Media[] tails)
        {
            return new RenderJob {
                Source = Source, Tail = Picture ? null : tails[(int)Kind], Logo = logo,
                Box = Box.Copy(), Boxes = Marks.Select(t=>t.Box.Copy()).ToArray(),
                KeepSeconds = Keep, Width = W, Height = H
            };
        }
    }

    internal static class Batch
    {
        public const string DefaultSuffix = "_映标";
        static readonly char[] InvalidCharacters = Path.GetInvalidFileNameChars();

        public static string SuffixError(string suffix)
        {
            if (suffix == null || suffix.Trim().Length != suffix.Length)
                return "文件名后缀两端不能有空白。留空可保留原名。";
            if (suffix.IndexOfAny(InvalidCharacters) >= 0)
                return "文件名后缀不能包含控制字符或 \\ / : * ? \" < > |";
            if (suffix.Length > 251)
                return "文件名后缀过长，请缩短。";
            return null;
        }

        public static string Extension(Media source)
        {
            if (!source.IsImage) return ".mp4";
            string ext = System.IO.Path.GetExtension(source.Path).ToLowerInvariant();
            return ext == ".jpeg" || ext == ".jpg" || ext == ".jpe" || ext == ".jfif" ? ".jpg" : ".png";
        }

        public static string FileName(Media source, string suffix)
        {
            string message = SuffixError(suffix);
            if (message != null) throw new ArgumentException(message);
            string stem = Path.GetFileNameWithoutExtension(source.Path) + suffix;
            string name = stem + Extension(source);
            if (name.Length > 255)
                throw new ArgumentException("添加后缀后文件名超过 255 个字符，请缩短后缀。\n" + Path.GetFileName(source.Path));
            // A valid name such as CO can become the reserved Windows device CON.
            string device = stem.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" ||
                device == "CONIN$" || device == "CONOUT$" ||
                (device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) &&
                 "123456789¹²³".IndexOf(device[3]) >= 0))
                throw new ArgumentException("添加后缀后会使用 Windows 保留名称，请换一个后缀。\n" + name);
            return name;
        }

        public static string Write(RenderJob job, string folder, Action<double> report, CancellationToken token)
        {
            return Write(job, folder, DefaultSuffix, report, token);
        }

        public static string Write(RenderJob job, string folder, string suffix, Action<double> report, CancellationToken token)
        {
            string fileName = FileName(job.Source, suffix);
            string ext = Extension(job.Source);
            string tmp = Path.Combine(folder, ".framemark-" + Guid.NewGuid().ToString("N") + ext);
            string name = fileName.Substring(0, fileName.Length - ext.Length);
            job.Output = tmp;
            try
            {
                Renderer.Export(job, report, token);
                token.ThrowIfCancellationRequested();
                if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0) throw new InvalidDataException("没有生成有效的输出文件。");
                for (int i = 1; ; i++)
                {
                    string candidate = i == 1 ? fileName : name + "_" + i + ext;
                    if (candidate.Length > 255)
                        throw new IOException("重名编号会使文件名过长，请缩短后缀。");
                    string target = Path.Combine(folder, candidate);
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    try { File.Move(tmp, target); return target; }
                    catch (IOException) { if (!File.Exists(target)) throw; }
                }
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
