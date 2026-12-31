using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        // Local visual check with an explicit destination and user-supplied fixtures.
        public void CaptionExamples(string destination, string text, string[] paths)
        {
            ChooseOutput(destination);
            SetMode(TrimMode.Keep);
            Check("CaptionEnabled").IsChecked = true;
            Field("CaptionText").Text = text;
            Field("Suffix").Text = "_底部小字";
            Label("ImportText").Text = "底部小字示例";
            foreach (var path in paths)
            {
                var source = Probe.Read(path, CancellationToken.None);
                var item = new Item { Source = source, Path = source.Path, Enabled = true, Analyzed = true };
                if (!item.Picture) item.ManualKeep = System.Math.Min(3, source.Duration);
                items.Add(item);
            }
            Plans();
            UpdateBusy();
            files.SelectedIndex = 0;
            Pump(() => preview == null);
            Assert(UI<Image>("Composite").Source != null, Label("FrameNote").Text);
            Snapshot("caption-preview", 1420, 892);
            Directory.CreateDirectory(output);
            var batch = RunBatch(items.ToArray());
            Pump(() => batch.IsCompleted && preview == null);
            batch.GetAwaiter().GetResult();
            foreach (var item in items)
            {
                Assert(item.Status == "已导出", item.Tip);
                System.Console.WriteLine(item.Details);
            }
        }

        public void CheckCaptions(string root)
        {
            string folder = Path.Combine(root, "渲染 checks");
            ChooseOutput(Path.Combine(root, "小字导出"));
            foreach (string name in new[] { "透明图.png", "方标.png" })
            {
                var source = Probe.Read(Path.Combine(folder, name), CancellationToken.None);
                items.Add(new Item { Source = source, Path = source.Path, Enabled = true, Analyzed = true });
            }
            files.SelectedIndex = 0;
            UpdateBusy();
            Pump(() => preview == null);

            var enabled = Check("CaptionEnabled");
            var options = UI<StackPanel>("CaptionOptions");
            var size = UI<Slider>("CaptionSize");
            var text = Field("CaptionText");
            var composite = UI<Image>("Composite");
            Assert(enabled.IsChecked != true && options.Visibility == Visibility.Collapsed &&
                !PlanFor(Current).HasCaption && composite.Source == null, "Caption starts disabled");
            enabled.IsChecked = true;
            Assert(options.Visibility == Visibility.Visible && size.Minimum == 12 && size.Maximum == 72 &&
                size.Value == 36, "Caption controls and size range");
            text.Text = new string('A', 301);
            Assert(!PlanFor(Current).HasCaption && Label("CaptionCount").Text.Contains("缩短"), "Do not silently truncate long captions");
            text.Text = "批量测试 100%";
            Pump(() => preview == null);
            var original = PlanFor(Current);
            Assert(original.Logo == null && original.Caption == text.Text && original.CaptionSize == 36 &&
                composite.Source is BitmapSource && ((BitmapSource)composite.Source).PixelWidth == Current.W &&
                composite.Visibility == Visibility.Visible && !surface.IsHitTestVisible &&
                UI<Canvas>("Overlay").Visibility == Visibility.Collapsed, "Caption-only paired preview without editing handles");

            var previous = composite.Source;
            size.Value = 54;
            Pump(() => preview == null);
            Assert(composite.Source != null && composite.Source != previous && lastPreview.CaptionSize == 54,
                "Resizing refreshes the preview without a logo");
            previous = composite.Source;
            text.Text = "第二版";
            Pump(() => preview == null);
            Assert(composite.Source != null && composite.Source != previous && lastPreview.Caption == text.Text &&
                original.CaptionSize == 36 && original.Caption != text.Text, "Caption changes use a fresh plan");
            Btn("Compare").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(UI<Image>("Frame").Visibility == Visibility.Visible &&
                UI<Canvas>("Brand").Visibility == Visibility.Collapsed, "Compare without caption");
            Btn("Compare").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(composite.Visibility == Visibility.Visible && UI<Canvas>("Brand").Visibility == Visibility.Visible,
                "Restore caption");

            Btn("Run").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(() => !exporting && preview == null);
            foreach (var item in items)
            {
                Assert(item.Status == "已导出" && File.Exists(item.Details), item.Tip);
                using (var image = new System.Drawing.Bitmap(item.Details))
                    Assert(image.GetPixel(0, image.Height - 1).ToArgb() == System.Drawing.Color.Black.ToArgb(),
                        "Caption-only export adds the black strip to every image");
            }
            LoadAsset(Path.Combine(folder, "透明标.png"), -1);
            Pump(() => !loadingAsset && preview == null);
            Assert(composite.Source != null && lastPreview.Logo != null && lastPreview.HasCaption && surface.IsHitTestVisible,
                "Logo and caption together");
            Snapshot("caption-logo", 1120, 720);
            enabled.IsChecked = false;
            Pump(() => preview == null);
            Assert(options.Visibility == Visibility.Collapsed && !lastPreview.HasCaption &&
                lastPreview.Logo != null && composite.Source != null, "Disabling a caption keeps the logo");
            enabled.IsChecked = true;
            Assert(PlanFor(Current).Caption == "第二版" && PlanFor(Current).CaptionSize == 54, "Toggle retains the last caption");
            text.Text = "   ";
            Btn("Run").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!exporting && !PlanFor(Current).HasCaption, "Blank enabled caption blocks export even with a logo");
            Pump(() => preview == null);
        }
    }
}
