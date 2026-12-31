using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        readonly Button[] slotButtons = new Button[Layout.Count], removeButtons = new Button[Layout.Count];
        readonly TextBlock[] slotNames = new TextBlock[Layout.Count];
        LogoBox Box { get { return Current == null ? defaults[(int)Shape.Square] : Current.Box; } }
        readonly string[] modes = { "AutoMode", "KeepMode", "FixedMode" };

        void WireSettings()
        {
            for (int i = 0; i < Layout.Count; i++) MakeSlot(i);
            for (int i = 0; i < modes.Length; i++)
            {
                int index = i;
                Bind(modes[index], delegate { SetMode((TrimMode)index); DetectMissing(); });
            }
            SetMode(TrimMode.Auto);
            Bind("PickTails", MatchFolder);
            Bind("PickLogo", () => PickAsset(-1));
            Bind("RemoveLogo", delegate { logo = null; UI<Image>("LogoIcon").Source = UI<Image>("Mark").Source = null; AssetsChanged(); });
            Bind("ResetBox", delegate {
                if (Current == null) return;
                MergeDetections(Current,true);
                hidden = drawing = adding = false;
                PaintBox();
            });
            Check("BlurCheck").Click += delegate {
                bool enabled = Check("BlurCheck").IsChecked == true;
                foreach (var b in defaults) b.Blur = enabled;
                foreach (var it in items.Where(i=>i.Valid))
                {
                    foreach (var mark in it.Marks) mark.Box.Blur = enabled;
                    it.Edit();
                }
                hidden = false; PaintBox();
            };
            Bind("Rescan", RecheckLogos);
            Btn("Learn").Content = "匹配同款";
            Bind("Learn", Learn);
            Bind("TL", () => Anchor(false,false)); Bind("TR", () => Anchor(true,false));
            Bind("BL", () => Anchor(false,true)); Bind("BR", () => Anchor(true,true));
            Bind("ApplyShape", () => ApplyBox(false));
            Bind("ApplyAll", () => ApplyBox(true));
            HighlightCorner(1);
            WireCaption();
            Field("Suffix").TextChanged += delegate { UpdateNameHint(); };
            Field("Suffix").IsKeyboardFocusWithinChanged += delegate { UpdateNameHint(); };
            foreach (string key in new[] { "BW", "BH", "Seconds" })
            {
                var field = Field(key);
                field.LostKeyboardFocus += delegate { CommitField(field); };
                field.KeyDown += delegate(object sender, KeyEventArgs ev) {
                    if (ev.Key == Key.Enter) { CommitField(field); Keyboard.ClearFocus(); ev.Handled = true; }
                };
            }
            AssetsChanged();
        }

        void UpdateNameHint()
        {
            var suffix = Field("Suffix");
            var hint = Label("FileHint");
            bool editing = suffix.IsKeyboardFocusWithin;
            Show("Status", !editing);
            Show("FileHint", editing);
            try
            {
                var source = Current == null ? new Media { Path="示例.mp4" } : Current.Source;
                hint.Text = "导出为  " + Batch.FileName(source, suffix.Text);
                hint.Foreground = Ink("Mint");
            }
            catch (ArgumentException e)
            {
                hint.Text = e.Message.Split('\n')[0];
                hint.Foreground = Brushes.LightSalmon;
            }
            hint.ToolTip = hint.Text;
        }

        void MakeSlot(int i)
        {
            var panel = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var kind = new TextBlock { Text = Layout.Names[i], Width = 38, Foreground = Ink("Body"), FontSize = 12 };
            panel.Children.Add(kind);
            var remove = removeButtons[i] = new Button {
                Content = "×", Style = (Style)View.FindResource("Ghost"), ToolTip = "取消使用这个尾版",
                Width = 26, FontSize = 17, Visibility = Visibility.Collapsed
            };
            remove.Click += delegate { tails[i] = null; AssetsChanged(); };
            DockPanel.SetDock(remove, Dock.Right);
            panel.Children.Add(remove);
            var choice = slotButtons[i] = new Button {
                Height = 34, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Color.FromRgb(34,41,53))
            };
            var inside = new DockPanel();
            var change = new TextBlock { Text = "\uE8E5", FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = Ink("Dim"), Margin = new Thickness(6,0,0,0) };
            DockPanel.SetDock(change,Dock.Right);
            inside.Children.Add(change);
            slotNames[i] = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            inside.Children.Add(slotNames[i]);
            choice.Content = inside;
            choice.Click += delegate { PickAsset(i); };
            choice.ToolTipOpening += delegate { PreviewTail(i); };
            ToolTipService.SetShowDuration(choice, 18000);
            choice.Drop += delegate(object sender, DragEventArgs e) {
                if (Busy || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (paths.Length == 1 && Probe.IsVideo(paths[0])) { e.Handled = true; LoadAsset(paths[0], i); }
            };
            panel.Children.Add(choice);
            UI<StackPanel>("TailSlots").Children.Add(panel);
        }

        async void PreviewTail(int i)
        {
            var media = tails[i];
            var panel = slotButtons[i].ToolTip as StackPanel;
            if (panel == null || media == null || panel.Tag != null) return;
            panel.Tag = media;
            var token = lifetime.Token;
            try
            {
                int width = Layout.Width((Shape)i), height = Layout.Height((Shape)i);
                var still = await Task.Run(() => Bitmap(Renderer.Preview(media, width, height, media.Duration / 2, token)));
                if (tails[i] != media || token.IsCancellationRequested) return;
                panel.Children.Insert(0, new Image { Source = still, MaxHeight = 210, MaxWidth = 270,
                    Stretch = Stretch.Uniform, Margin = new Thickness(0,0,0,8) });
            }
            catch (Exception) { panel.Tag = null; }
        }

        void TailTip(int i, Media media)
        {
            if (media == null) { slotButtons[i].ToolTip = "选择或拖入尾版视频"; return; }
            var previous = slotButtons[i].ToolTip as StackPanel;
            if (previous != null && previous.Tag == media) return;
            var panel = new StackPanel { MaxWidth = 290 };
            panel.Children.Add(new TextBlock { Text = media.Path, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = media.Width + " × " + media.Height + "  ·  " + Layout.Time(media.Duration), Margin = new Thickness(0,5,0,0) });
            slotButtons[i].ToolTip = panel;
        }

        void SetMode(TrimMode value)
        {
            mode = value;
            for (int k = 0; k < modes.Length; k++)
            {
                var b = Btn(modes[k]);
                bool active = k == (int)mode;
                b.Background = BrushOf(active ? "#214640" : "#282E39");
                b.Foreground = Ink(active ? "Mint" : "Body");
                b.BorderBrush = active ? BrushOf("#387D70") : Brushes.Transparent;
            }
            Show("SecondsRow", value == TrimMode.Fixed);
            Label("ModeNote").Text = value == TrimMode.Auto ? "有匹配的新尾版时，自动裁掉明显的静态尾版。可疑片尾保留，供你确认。"
                : value == TrimMode.Fixed ? "每条视频按指定秒数裁剪。过短的片段保留。单独设置的切点优先。"
                : "保留完整原片，再拼接匹配的新尾版。单独设置的切点优先。";
            Plans();
        }

        void CommitField(TextBox field)
        {
            double n;
            bool valid = double.TryParse(field.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n);
            if (field.Name == "Seconds")
            {
                if (valid && n >= .04 && n <= 86400) fixedSeconds = Math.Round(n, 2);
                field.Text = fixedSeconds.ToString("0.##", CultureInfo.InvariantCulture);
                Plans();
            }
            else if (Current != null)
            {
                double was = field.Name == "BW" ? Box.W : Box.H;
                string display = (was * 100).ToString("0.##", CultureInfo.InvariantCulture);
                if (!valid || n == double.Parse(display, CultureInfo.InvariantCulture) ||
                    Layout.Limit(n / 100, .005, 2) == was)
                {
                    field.Text = display;
                    return;
                }
                if (field.Name == "BW") Box.W = n / 100;
                else Box.H = n / 100;
                EditBox();
            }
        }

        void PickAsset(int index)
        {
            if (Busy && !scanning) return;
            var dialog = new OpenFileDialog {
                Title = index < 0 ? "选择 Logo 图片" : "选择" + Layout.Names[index] + "尾版",
                Filter = index < 0 ? "静态图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff;*.avif;*.jfif;*.jpe"
                    : "视频文件|*.mp4;*.mov;*.m4v;*.mkv;*.avi;*.webm;*.flv;*.wmv;*.mpg;*.mpeg;*.ts;*.mts;*.m2ts;*.3gp;*.3g2;*.vob;*.mxf;*.ogv;*.f4v;*.asf"
            };
            if (dialog.ShowDialog(View) == true) LoadAsset(dialog.FileName, index);
        }

        static BitmapSource Bitmap(byte[] data)
        {
            using (var stream = new MemoryStream(data))
            {
                var image = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                image.Freeze();
                return image;
            }
        }

        async void LoadAsset(string path, int index)
        {
            if (loadingAsset || exporting) return;
            loadingAsset = true; UpdateBusy();
            var token = lifetime.Token;
            try
            {
                var media = await Task.Run(() => Probe.Read(path, token));
                if (index == -1)
                {
                    if (!media.IsImage) throw new InvalidDataException("请指定静态图片作为 Logo。");
                    byte[] png = await Task.Run(() => Renderer.Preview(media, media.Width, media.Height, 0, token));
                    var mark = Bitmap(png);
                    media.Ink = LogoGeometry.Measure(mark, media.Width, media.Height);
                    var crop = LogoGeometry.Measure(mark,mark.PixelWidth,mark.PixelHeight);
                    var trimmed = new CroppedBitmap(mark,new Int32Rect(crop.X,crop.Y,crop.W,crop.H));
                    trimmed.Freeze();
                    UI<Image>("LogoIcon").Source = UI<Image>("Mark").Source = trimmed;
                    logo = media;
                    hidden = false;
                }
                else
                {
                    if (media.IsImage) throw new InvalidDataException("请使用视频作为尾版。");
                    if ((int)Layout.Type(media) != index && !Confirm("该视频是" + Layout.Names[(int)Layout.Type(media)] +
                        "，使用后将等比适配到" + Layout.Names[index] + "。继续吗？", "尾版方向不同")) return;
                    tails[index] = media;
                }
                AssetsChanged();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Error(e.Message); }
            finally { loadingAsset = false; UpdateBusy(); }
        }

        async void MatchFolder()
        {
            string path = FolderPicker.Choose(View, "选择新尾版文件夹", null);
            if (path == null) return;
            loadingAsset = true; UpdateBusy();
            var token = lifetime.Token;
            try
            {
                Say("正在匹配" + string.Join("、", Layout.Names) + "尾版…");
                var found = new Media[Layout.Count];
                var counts = new int[Layout.Count];
                int invalid = 0;
                await Task.Run(delegate {
                    var candidates = Probe.Find(path, false, null, null, token).Where(Probe.IsVideo);
                    foreach (var file in candidates)
                    {
                        token.ThrowIfCancellationRequested();
                        Media media;
                        try { media = Probe.Read(file, token); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception) { invalid++; continue; }
                        int index = (int)Layout.Type(media);
                        counts[index]++;
                        var other = found[index];
                        if (other == null || Score(media, index) < Score(other, index)) found[index] = media;
                    }
                });
                if (found.All(f => f == null)) { Say("未找到可用的新尾版"); Error("所选文件夹中没有可用的视频。请直接选择放置尾版的文件夹。"); return; }
                string summary = string.Join("\n", Enumerable.Range(0,Layout.Count).Select(i => Layout.Names[i] + "　" +
                    (found[i] == null ? "未找到，保留现有设置" : Path.GetFileName(found[i].Path) + (counts[i] > 1 ? "（从 " + counts[i] + " 个中选出）" : ""))));
                if (!Confirm(summary + (invalid > 0 ? "\n另有 " + invalid + " 个视频无法读取。" : "") + "\n\n使用这些尾版吗？", "确认匹配结果")) { Say("已取消匹配"); return; }
                for (int k = 0; k < found.Length; k++) if (found[k] != null) tails[k] = found[k];
                AssetsChanged();
                Say("已匹配 " + found.Count(x => x != null) + " 种比例的尾版");
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Say("尾版匹配失败"); Error(e.Message); }
            finally { loadingAsset = false; UpdateBusy(); }
        }

        static double Score(Media m, int i)
        {
            double w = Layout.Width((Shape)i), h = Layout.Height((Shape)i);
            return 100 * Math.Abs(Math.Log(m.Width * m.PixelAspect * h / (w * m.Height))) +
                Math.Abs(Math.Log(m.Height / h));
        }

        void AssetsChanged()
        {
            foreach (var it in items.Where(i => IsAsset(i.Path)).ToArray()) items.Remove(it);
            if (Current == null && items.Count > 0) files.SelectedItem = items.FirstOrDefault(i => i.Valid);
            Label("LogoName").Text = logo == null ? "选择 Logo 图片" : Path.GetFileName(logo.Path);
            Label("LogoHint").Text = logo == null ? "推荐透明背景 PNG" : logo.Width + " × " + logo.Height + "  ·  自动去透明边";
            Btn("PickLogo").ToolTip = logo == null ? "选择 Logo 图片" : logo.Path;
            Show("Plus", logo == null);
            Show("RemoveLogo", logo != null);
            ShowLogoTools();
            for (int i = 0; i < tails.Length; i++)
            {
                var tail = tails[i];
                slotNames[i].Text = tail == null ? "选择视频  ·  " + Layout.SizeText((Shape)i) : Path.GetFileName(tail.Path);
                slotNames[i].Foreground = Ink(tail == null ? "Dim" : "Mint");
                TailTip(i, tail);
                removeButtons[i].Visibility = tail == null ? Visibility.Collapsed : Visibility.Visible;
            }
            Plans();
            PaintBox();
        }

        void HighlightCorner(int active)
        {
            string[] keys = { "TL","TR","BL","BR" };
            for (int i=0;i<keys.Length;i++)
            {
                var button=Btn(keys[i]);
                button.Background=BrushOf(i==active ? "#214640" : "#282E39");
                button.Foreground=Ink(i==active ? "Mint" : "Body");
                button.BorderBrush=i==active ? BrushOf("#387D70") : Brushes.Transparent;
            }
        }
        void Anchor(bool right, bool bottom)
        {
            HighlightCorner((bottom ? 2 : 0)+(right ? 1 : 0));
            foreach (var b in defaults)
            {
                b.X = right ? .96 - b.W : .04;
                b.Y = bottom ? .96 - b.H : .04;
                Layout.Constrain(b);
            }
            foreach (var it in items.Where(i => i.Valid && i.UseDefault)) ResolveBox(it);
            PaintBox();
            Say("默认位置已更新，保留已定位和手调的素材");
        }
        void ApplyBox(bool all)
        {
            var current = Current;
            if (current == null || !current.ManualBox) return;
            var box = current.Box.Copy();
            box.Auto = false;
            int count = 0;
            HighlightCorner(-1);
            for (int k = 0; k < defaults.Length; k++) if (all || k == (int)current.Kind) defaults[k] = box.Copy();
            foreach (var it in items.Where(i => i.Valid && i.UseDefault && (all || i.Kind == current.Kind)))
            {
                it.Box = box.Copy();
                it.Edit();
                count++;
            }
            dirty = true;
            Say("已更新 " + count + " 个素材的默认位置，保留已定位和手调的素材");
        }
        void EditBox()
        {
            if (Current == null) return;
            Layout.Constrain(Box);
            Box.Auto = false;
            Current.ManualBox = true;
            hidden = false;
            dirty = true;
            Current.Edit();
            PaintBox();
        }
    }
}
