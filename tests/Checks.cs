using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FrameMark
{
    internal static class Checks
    {
        [STAThread]
        static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                Cli.Check();
                var root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests")).FullName;
                var editor = new Editor();
                Console.WriteLine("WPF loaded");
                if (args.Length >= 4 && args[0] == "--caption")
                {
                    editor.CaptionExamples(args[1], args[2], args.Skip(3).ToArray());
                    app.Shutdown();
                    return 0;
                }
                if (args.Length>=4 && args[0]=="--multi")
                {
                    editor.MultiExamples(args[1],args[2],args.Skip(3).ToArray());
                    app.Shutdown();
                    return 0;
                }
                if (args.Length > 1 && args[0] == "--review")
                {
                    editor.ReviewExample(args.Skip(1).ToArray());
                    app.Shutdown();
                    return 0;
                }
                if (args.Contains("--online"))
                {
                    Console.WriteLine("Verified signed release " + Updater.VerifyLatestForChecks(CancellationToken.None));
                    if (Updater.Check(CancellationToken.None) != null) throw new Exception("Local build is not current");
                    app.Shutdown();
                    return 0;
                }
                if ((args.Length == 4 || args.Length == 5) && args[0]=="--examples")
                {
                    editor.Examples(args[1],args[2],args[3],args.Length == 5 ? args[4] : Batch.DefaultSuffix);
                    app.Shutdown();
                    return 0;
                }
                editor.Snapshot("empty");
                if (!args.Contains("--ui"))
                {
                    ProbeChecks.Run(root);
                    Console.WriteLine("Probe passed");
                    ScannerChecks.Run(root);
                    BadgeChecks.Run(root);
                    MultiFindChecks.Run(root);
                    Console.WriteLine("Logo detection passed");
                    TailChecks.Run(root);
                    Console.WriteLine("Tail detection passed");
                    RenderChecks.Run(root);
                    MultiRenderChecks.Run(root);
                    CaptionRenderChecks.Run(root);
                    Console.WriteLine("Renderer passed");
                    FormatChecks.Run(root);
                    SuffixChecks.Run(root);
                    TailMatchChecks.Run(root);
                    UpdateChecks.Run(root);
                    Console.WriteLine("Tail grouping and signed updater passed");
                    Console.WriteLine("4:5 and suffix checks passed");
                }
                editor.WorkflowChecks(root, args);
                new Editor().CheckCaptions(root);
                Console.WriteLine("Workflow passed");
                app.Shutdown();
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.ToString());
                return 1;
            }
        }
    }

    internal sealed partial class Editor
    {
        static void Assert(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        static void Pump(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            do {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                if (clock.ElapsedMilliseconds > 180000) throw new Exception("Timed out in WPF");
                Thread.Sleep(8);
            } while (!done());
        }

        public void Snapshot(string stem, int w = 1320, int h = 796)
        {
            var root = (FrameworkElement)View.Content;
            root.Measure(new Size(w,h));
            root.Arrange(new Rect(0,0,w,h));
            root.UpdateLayout();
            Pump(() => true);
            root.UpdateLayout();
            var image = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,stem+".png"))) png.Save(stream);
        }

        public void WorkflowChecks(string root, string[] args)
        {
            string folder = Path.Combine(root,"渲染 checks");
            string marks = Path.Combine(folder,"透明标.png");
            string tail = Path.Combine(folder,"新尾版.mp4");
            string inputPath = Path.Combine(root, "混合素材");
            Directory.CreateDirectory(inputPath);
            File.Copy(Path.Combine(root,"片尾 切换.mp4"), Path.Combine(inputPath,"01 活动预告.mp4"), true);
            File.Copy(Path.Combine(folder,"透明图.png"), Path.Combine(inputPath,"02 宣传图.png"), true);
            File.Copy(Path.Combine(folder,"旋转.mp4"), Path.Combine(inputPath,"03 竖屏.mp4"), true);
            File.Copy(Path.Combine(folder,"方屏.mp4"), Path.Combine(inputPath,"04 方屏.mp4"), true);
            File.Copy(Path.Combine(root,"片尾 双静态.mp4"), Path.Combine(inputPath,"05 转场.mp4"), true);
            LoadAsset(marks, -1);
            Pump(() => !loadingAsset);
            Assert(logo!=null, "Load logo");
            LoadAsset(tail, 0);
            Pump(() => !loadingAsset);
            PreviewTail(0);
            Pump(() => ((StackPanel)slotButtons[0].ToolTip).Children.Count == 3);
            Scan(inputPath);
            Pump(() => !scanning && preview == null);
            Console.WriteLine("Scan done " + Label("Status").Text);
            Assert(items[0].Detection!=null,"Tail detection finished");
            Assert(items.Count == 5 && items.All(it => it.Valid), "Scan mixed folder");
            Assert(items[0].Detection.Confident && Math.Abs(items[0].Keep - 11.4)<.01, "Detected cut");
            Assert(items[4].Review && items[4].Keep == items[4].Source.Duration, "Uncertain cut remains intact");
            Assert(items[2].H == 1920 && items[3].H == items[3].W, "Shape selection");
            ReviewChecks();
            var img = items[1];
            Assert(logo.Ink != null && logo.Ink.W == 40 && logo.Ink.H == 20, "Trim logo alpha");
            Assert(items.All(it=>it.Analyzed && !it.ScanError), "Scan all logos on import");
            CheckFallback();
            CheckMarkControls();
            Assert(img.Plan(logo,tails).Tail == null && img.W == 301 && img.H == 213, "Image geometry");
            seek.Value = 4.5;
            Pump(() => preview == null);
            Assert(UI<Image>("Frame").Source != null && Current.Cursor == 4.5, "Frame preview");
            Assert(UI<Image>("Composite").Source != null && UI<Image>("Frame").Visibility == Visibility.Collapsed,
                "Composited preview is visible by itself");
            hidden = true; PaintBox();
            Assert(UI<Image>("Frame").Visibility == Visibility.Visible && UI<Canvas>("Brand").Visibility == Visibility.Collapsed, "Compare unmarked");
            hidden = false; PaintBox();
            var actions = UI<FrameworkElement>("ManualActions");
            CommitField(Field("BW"));
            Assert(!Current.ManualBox && actions.Visibility == Visibility.Collapsed, "Unchanged size keeps automatic position");
            Field("Suffix").Text = "_LUXI";
            Assert(Label("FileHint").Text.EndsWith("_LUXI.mp4"), "Custom filename preview");
            Field("Suffix").Text = Batch.DefaultSuffix;
            Field("BH").Text = "19.9";
            CommitField(Field("BH"));
            Assert(Current.ManualBox && actions.Visibility == Visibility.Visible, "Manual size actions");
            Btn("ResetBox").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!Current.ManualBox && actions.Visibility == Visibility.Collapsed, "Reset hides manual actions");
            Pump(()=>preview == null);
            Snapshot("video");
            Snapshot("compact",1030,615);
            drag = 5;
            down = new Point(surface.Width * .2, surface.Height * .1);
            MoveBox(new Point(surface.Width * .4, surface.Height * .3));
            Assert(Math.Abs(Box.X-.2) < 1e-6 && Math.Abs(Box.Y-.1) < 1e-6 && Math.Abs(Box.W-.2) < 1e-6 && Math.Abs(Box.H-.2) < 1e-6, "Draw in preview");
            drag = -1;
            Assert(actions.Visibility == Visibility.Visible, "Drawing exposes actions");
            files.SelectedIndex = 1;
            Assert(actions.Visibility == Visibility.Collapsed, "Other item starts automatic");
            files.SelectedIndex = 0;
            Pump(()=>preview == null);
            Assert(actions.Visibility == Visibility.Visible && UI<Image>("Composite").Source != null, "Return to hand-adjusted item");
            Assert(Score(new Media { Width=1920, Height=1080 },0) < Score(new Media { Width=1280, Height=720 },0), "Prefer target resolution");
            Assert(Score(new Media { Width=1280, Height=720 },0) < Score(new Media { Width=1440, Height=1080 },0), "Prefer proper aspect");
            var first = Current;
            SetKeep(8);
            SetMode(TrimMode.Keep);
            Assert(first.Keep == 8, "Manual override");
            SetKeep(null);
            Assert(first.Keep == first.Source.Duration, "Reset");
            SetMode(TrimMode.Fixed);
            Assert(first.Keep == first.Source.Duration - 5 && items[2].Keep == items[2].Source.Duration, "Fixed and too short");
            SetMode(TrimMode.Auto);
            first.HasTail = false;
            Assert(first.Keep == first.Source.Duration, "Automatic trimming requires replacement");
            first.HasTail = true;
            Box.X = .22;
            ApplyBox(false);
            Assert(img.Box.X == .22 && items[2].Box.X != .22, "Apply by shape");
            Box.X = .44;
            Assert(img.Box.X == .22, "No mutable references shared");
            SetKeep(.5);
            tails[1] = items[2].Source;
            tails[2] = items[3].Source;
            Plans();
            Assert(items[2].Plan(logo,tails).Tail == tails[1] && items[3].Plan(logo,tails).Tail == tails[2], "Tail assignment by output shape");
            tails[1] = tails[2] = null;
            Plans();
            Directory.CreateDirectory(output);
            var selected = new[] { first, img, items[2], items[3] };
            var task = RunBatch(selected);
            Pump(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            foreach (var it in selected)
            {
                Assert(it.Status == "已导出", it.Tip);
                var result = Probe.Read(it.Details, CancellationToken.None);
                Assert(result.Width == it.W && result.Height == it.H, "Actual dimensions");
                if (it == first) Assert(Math.Abs(result.Duration - 1) < .01, "Trim and replace");
            }
            string last = img.Details;
            var second = Batch.Write(img.Plan(logo,tails), output, null, CancellationToken.None);
            Assert(last != second && File.Exists(last) && File.Exists(second), "Never overwrite");
            bool cancelled = false;
            try { Batch.Write(first.Plan(logo,tails),output,null,new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Assert(cancelled && !Directory.EnumerateFiles(output,".framemark-*").Any(), "Cleanup after cancellation");
            using (var stop = new CancellationTokenSource())
            {
                cancelled = false;
                var longer = first.Plan(logo,tails);
                longer.KeepSeconds = first.Source.Duration;
                try { Batch.Write(longer,output, pct => { if (pct < 1) stop.Cancel(); }, stop.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                Assert(cancelled && !Directory.EnumerateFiles(output,".framemark-*").Any(), "Cleanup during encoding");
            }
            var priorOutput = new Item { Source = img.Source, Path = second, Box = img.Box.Copy(), Enabled = true };
            items.Add(priorOutput);
            ChooseOutput(output);
            Assert(!priorOutput.Enabled && img.Enabled, "Skip previous exports under the new destination");
            items.Remove(priorOutput);
            if (args.Contains("--sample"))
            {
                SetKeep(null);
                UI<ProgressBar>("Progress").Value = 0;
                var source = Probe.Read(args.Last(), CancellationToken.None);
                var sample = new Item { Source = source, Path = "示例图片.png", Enabled = true,
                    Box = new LogoBox() };
                sample.Found=LogoFinder.Find(source,null,CancellationToken.None);
                sample.Analyzed=true;
                ResolveBox(sample);
                Assert(sample.Found!=null && sample.Box.X>.65 && sample.Box.Y<.2, "Screenshot automatic detection");
                items.Insert(0, sample);
                using (var icon = new System.Drawing.Icon(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FrameMark.ico"),128,128))
                using (var bitmap = icon.ToBitmap()) bitmap.Save(Path.Combine(root,"FrameMark.png"),System.Drawing.Imaging.ImageFormat.Png);
                LoadAsset(Path.Combine(root,"FrameMark.png"),-1);
                files.SelectedItem = sample;
                Pump(() => !loadingAsset && preview == null);
                var result = Batch.Write(sample.Plan(logo,tails),root,null,CancellationToken.None);
                Console.WriteLine("Sample path " + result);
                using (var pic = new System.Drawing.Bitmap(result))
                using (var original = new System.Drawing.Bitmap(args.Last()))
                {
                    Assert(pic.Width == original.Width && pic.Height == original.Height, "Sample size");
                    Assert(pic.GetPixel(710,144) != original.GetPixel(710,144), "Replaced original logo");
                    Assert(pic.GetPixel(632,73) == original.GetPixel(632,73), "Outside unchanged");
                }
                Say("示例预览  ·  使用应用图标测试遮盖范围");
                Snapshot("sample");
            }
        }

        public void Examples(string inputFolder, string logoPath, string destination, string suffix)
        {
            Field("Suffix").Text = suffix;
            SetMode(TrimMode.Keep);
            LoadAsset(logoPath,-1);
            Pump(()=>!loadingAsset);
            Assert(logo!=null && logo.Ink!=null, "Logo load");
            ChooseOutput(destination);
            Scan(inputFolder);
            Pump(()=>!scanning && preview==null);
            Assert(items.Count>0 && items.All(i=>i.Valid && i.Analyzed && !i.ScanError), "Identification");
            foreach(var it in items)
            {
                var p=LogoGeometry.For(it.Plan(logo,tails));
                Console.WriteLine(it.Name + "  " + (it.Found==null ? "默认" : it.Found.Method) + "  " + p.X + "," + p.Y + "  " + p.W + " × " + p.H);
            }
            Assert(UI<Image>("Composite").Source != null, Label("FrameNote").Text);
            Snapshot("logo-auto",1340,823);
            Directory.CreateDirectory(output);
            var task = RunBatch(items.ToArray());
            Pump(()=>task.IsCompleted);
            task.GetAwaiter().GetResult();
            foreach(var it in items)
            {
                Assert(!it.Failed && it.Status=="已导出", it.Tip);
                var dest=Probe.Read(it.Details,CancellationToken.None);
                Assert(dest.Width==it.W && dest.Height==it.H && Math.Abs(dest.Duration-it.Source.Duration)<.04 && dest.HasAudio==it.Source.HasAudio, "Output metadata " + it.Name);
            }
            Console.WriteLine("Validated " + items.Count + " examples");
        }

        void CheckFallback()
        {
            var it=items[0];
            var original=it.Found;
            it.Found=new LogoHit { X=.73, Y=.04, W=.27, H=.19, Method="测试" };
            ResolveBox(it);
            var x=it.Box.X;
            Anchor(false,true);
            Assert(it.Box.X==x && it.Box.Auto && items[1].Box.X==.04,"Anchor changes only unmatched");
            Anchor(true,false);
            it.Found=original;
            ResolveBox(it);
            var b=new LogoBox { X=-.12, Y=1.01, W=.25, H=.12 };
            Layout.Constrain(b);
            Assert(b.X==-.12 && b.Y>.9 && b.Y+b.H>1, "Outside canvas permitted");
        }
    }
}
