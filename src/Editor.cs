using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        public readonly Window View;
        readonly ObservableCollection<Item> items = new ObservableCollection<Item>();
        readonly Media[] tails = new Media[Layout.Count];
        readonly LogoBox[] defaults = Enumerable.Range(0,Layout.Count).Select(i => Layout.Initial((Shape)i)).ToArray();
        readonly ListBox files;
        readonly Slider seek;
        readonly Canvas surface;
        Media logo;
        string input, output;
        bool customOutput, scanning, exporting, loadingAsset, closing, dirty, updating;
        TrimMode mode;
        double fixedSeconds = 5;
        CancellationTokenSource operation, preview;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        Item Current { get { var it = files.SelectedItem as Item; return it != null && it.Valid ? it : null; } }
        bool Busy { get { return scanning || exporting || loadingAsset || updating; } }
        T UI<T>(string name) where T : FrameworkElement { return (T)View.FindName(name); }
        Button Btn(string name) { return UI<Button>(name); }
        TextBlock Label(string name) { return UI<TextBlock>(name); }
        CheckBox Check(string name) { return UI<CheckBox>(name); }
        TextBox Field(string name) { return UI<TextBox>(name); }
        Brush Ink(string key) { return (Brush)View.FindResource(key); }
        void Show(string name, bool yes) { UI<FrameworkElement>(name).Visibility = yes ? Visibility.Visible : Visibility.Collapsed; }
        void Say(string s) { Label("Status").Text = s; Label("Status").ToolTip = s; }
        void Bind(string name, Action action) { Btn(name).Click += delegate { action(); }; }

        public void Error(string s)
        {
#if CHECKS
            Console.Error.WriteLine(s);
#else
            if (!closing) MessageBox.Show(View, s.Length > 1250 ? s.Substring(0,1250) : s, "映标 · 提示", MessageBoxButton.OK, MessageBoxImage.Warning);
#endif
        }
        bool Confirm(string s, string title)
        {
            return MessageBox.Show(View, s, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        public Editor()
        {
            View = Program.Load();
            files = UI<ListBox>("Files");
            seek = UI<Slider>("Seek");
            surface = UI<Canvas>("Surface");
            files.ItemsSource = items;
            files.SelectionChanged += delegate { SelectItem(); };
            files.MouseDoubleClick += delegate {
                var item = files.SelectedItem as Item;
                if (item != null && item.Failed) Error(item.Tip);
            };
            Bind("Help", Help);
            Bind("Upgrade", CheckUpdate);
            Bind("Pick", ChooseInput);
            Bind("Import", ChooseInput);
            Bind("Reload", () => Scan(input));
            Bind("Run", Export);
            Bind("Stop", delegate {
                if (operation == null) return;
                Btn("Stop").IsEnabled = false;
                Say("正在停止…");
                operation.Cancel();
            });
            Bind("Dest", delegate {
                string path = FolderPicker.Choose(View, "选择输出文件夹", output ?? input);
                if (path != null) ChooseOutput(path);
            });
            Bind("Open", delegate {
                try {
                    if (!Directory.Exists(output)) { Error("输出目录将在首次导出时创建。"); return; }
                    Process.Start(new ProcessStartInfo("explorer.exe", Cli.Quote(output)) { UseShellExecute = true });
                }
                catch (Exception e) { Error(e.Message); }
            });
            Check("Recursive").Click += delegate {
                if (input != null && !Scan(input)) Check("Recursive").IsChecked = Check("Recursive").IsChecked != true;
            };
            Check("SelectAll").Click += delegate {
                bool value = Check("SelectAll").IsChecked == true;
                selecting = true;
                foreach (var it in items.Where(i => i.Valid)) it.Enabled = value;
                selecting = false;
                Counts();
            };
            WireReviews();
            View.DragOver += delegate(object sender, DragEventArgs ev) {
                ev.Effects = !Busy && ev.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                ev.Handled = true;
            };
            View.Drop += delegate(object sender, DragEventArgs ev) {
                if (Busy || !ev.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] paths = (string[])ev.Data.GetData(DataFormats.FileDrop);
                if (paths.Length == 1 && Directory.Exists(paths[0])) Scan(paths[0]);
                else if (paths.Length == 1 && Probe.IsImage(paths[0])) LoadAsset(paths[0], -1);
                else Error("请拖入一个素材文件夹，或单独拖入一张 Logo 图片。");
            };
            View.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (updating) { e.Cancel = true; Say("正在检查或安装更新，请稍候"); return; }
                if (exporting || scanning)
                {
                    if (!Confirm("关闭将停止当前任务，已经导出的文件会保留。确定退出吗？", "停止并退出")) { e.Cancel = true; return; }
                    // A modal prompt pumps dispatcher work, so the batch may already be done.
                    if (operation != null)
                    {
                        e.Cancel = true;
                        closing = true;
                        operation.Cancel();
                        return;
                    }
                }
                closing = true;
                lifetime.Cancel();
                CancelPreview();
            };
            WirePreview();
            WireSettings();
            ShowOutput();
            SelectItem();
            UpdateBusy();
        }

        void ShowOutput()
        {
            Label("DestName").Text = output ?? "素材文件夹下的「映标输出」";
            Label("DestName").ToolTip = output;
            Btn("Open").IsEnabled = Directory.Exists(output);
        }

        void ChooseOutput(string path)
        {
            output = Path.GetFullPath(path);
            customOutput = true;
            ShowOutput();
            if (input == null) return;
            string root = Path.GetFullPath(input).TrimEnd('\\') + "\\";
            string target = output.TrimEnd('\\') + "\\";
            if (target.Length <= root.Length || !target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
            int skipped = 0;
            selecting = true;
            foreach (var it in items.Where(i => i.Enabled && i.Path.StartsWith(target, StringComparison.OrdinalIgnoreCase)))
            {
                it.Enabled = false;
                skipped++;
            }
            selecting = false;
            Counts();
            if (skipped > 0) Say("已取消勾选新输出目录里的 " + skipped + " 个文件，避免重复处理");
        }

        bool selecting;
        void Counts()
        {
            int n = items.Count(i => i.Valid && i.Enabled);
            int valid = items.Count(i => i.Valid);
            int check = items.Count(Pending);
            Label("Count").Text = items.Count.ToString();
            Label("RunText").Text = n == 0 ? "批量导出" : "批量导出  (" + n + ")";
            Btn("Run").IsEnabled = !Busy && n > 0;
            Btn("Review").Content = "待确认  " + check;
            Btn("Review").IsEnabled = Btn("NextReview").IsEnabled = check > 0 && !exporting && !updating;
            RefreshReviewActions();
            Check("SelectAll").Content = valid == 0 ? "全选" : "全选  " + n + " / " + valid;
            Check("SelectAll").IsChecked = valid > 0 && valid == n;
            Check("SelectAll").IsEnabled = valid > 0 && !exporting;
            Show("NoFiles", items.Count == 0);
        }

        void UpdateBusy()
        {
            foreach (var key in new[] { "Import", "Pick", "Dest" }) Btn(key).IsEnabled = !Busy;
            Btn("Reload").IsEnabled = !Busy && input != null;
            Check("Recursive").IsEnabled = !Busy;
            Btn("Upgrade").IsEnabled = !Busy;
            files.IsEnabled = !exporting;
            Field("Suffix").IsEnabled = !exporting;
            UI<ScrollViewer>("Settings").IsEnabled = !exporting && !loadingAsset;
            UI<Border>("TrimPanel").IsEnabled = !exporting;
            surface.IsEnabled = !exporting;
            Show("Run", !scanning && !exporting);
            Show("Stop", scanning || exporting);
            Btn("Stop").IsEnabled = true;
            Btn("Stop").Content = scanning ? "停止扫描" : "停止导出";
            Btn("Format").IsEnabled = !exporting && Current != null && !Current.Picture;
            Btn("Draw").IsEnabled = Current != null && !exporting;
            Btn("Compare").IsEnabled = Current != null && !exporting;
            Btn("Learn").IsEnabled = Current != null && !Busy;
            Btn("Rescan").IsEnabled = items.Any(i => i.Valid) && !Busy;
            Counts();
        }

        void ChooseInput()
        {
            string path = FolderPicker.Choose(View, "选择视频和图片所在的文件夹", input);
            if (path != null) Scan(path);
        }

        public bool Scan(string path)
        {
            if (Busy || path == null) return false;
            if (dirty && !Confirm("重新读取文件夹会清除单个素材的位置和裁剪调整。继续吗？", "重新扫描")) return false;
            LoadFolder(Path.GetFullPath(path));
            return true;
        }

        bool IsAsset(string path)
        {
            return tails.Concat(new[] { logo }).Any(x => x != null && String.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        async void LoadFolder(string path)
        {
            bool recursive = Check("Recursive").IsChecked == true;
            input = path;
            if (!customOutput) output = Path.Combine(input, "映标输出");
            ShowOutput();
            Label("ImportText").Text = new DirectoryInfo(input).Name;
            Btn("Import").ToolTip = input + "\n点击更换文件夹";
            tailHistory.Clear();
            items.Clear();
            dirty = false;
            scanning = true;
            UpdateBusy();
            Label("EmptyList").Text = "正在读取素材…";
            SelectItem();
            Label("DropTitle").Text = "正在扫描文件夹";
            Say("正在查找素材…");
            var progress = UI<ProgressBar>("Progress");
            progress.Value = 0;
            operation = new CancellationTokenSource();
            var token = operation.Token;
            try
            {
                var names = await Task.Run(() => Probe.Find(input, recursive, output, null, token));
                for (int k = 0; k < names.Count; k++)
                {
                    token.ThrowIfCancellationRequested();
                    string file = names[k];
                    if (IsAsset(file)) continue;
                    Say("读取素材  " + (k + 1) + " / " + names.Count + "   " + Path.GetFileName(file));
                    var it = new Item { Path = file };
                    try
                    {
                        it.Source = await Task.Run(() => Probe.Read(file, token));
                        if (IsAsset(file)) continue;
                        it.Enabled = true;
                        it.Box = defaults[(int)it.Kind].Copy();
                        UpdatePlan(it);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e) { it.Failed = true; it.Details = e.Message; }
                    it.PropertyChanged += delegate(object sender, System.ComponentModel.PropertyChangedEventArgs ev) {
                        if (ev.PropertyName == "Enabled" && !selecting) Counts();
                    };
                    items.Add(it);
                    if (it.Valid && Current == null) files.SelectedItem = it;
                    progress.Value = .25 * (k+1) / names.Count;
                    if (k % 10 == 0) Counts();
                }
                Counts();
                await ScanMarks(token,.25,.45);
                var clips = items.Where(i => i.Valid && !i.Picture).ToArray();
                for (int k = 0; k < clips.Length; k++)
                {
                    var clip = clips[k];
                    token.ThrowIfCancellationRequested();
                    if (mode != TrimMode.Auto || !items.Contains(clip)) continue;
                    Say("检查旧尾版  " + (k + 1) + " / " + clips.Length + "   " + clip.Name);
                    await Detect(clip, token);
                    progress.Value = .70 + .30 * (k+1) / clips.Length;
                }
                Say("已读取 " + items.Count(i => i.Valid) + " 个素材  ·  " + FoundInfo() +
                    (items.Any(i => !i.Valid) ? "  ·  " + items.Count(i => !i.Valid) + " 个读取失败，双击查看" : "") +
                    (items.Any(Pending) ? "  ·  " + items.Count(Pending) + " 个尾版待确认" : ""));
            }
            catch (OperationCanceledException) { Say("已停止扫描，保留已读取的素材"); }
            catch (Exception e) { Error(e.Message); Say("扫描中断"); }
            finally { FinishScan(); }
        }

        async Task Detect(Item clip, CancellationToken token)
        {
            clip.Checking = true;
            clip.Changed();
            try
            {
                clip.Detection = await Task.Run(() => TailDetector.Detect(clip.Source, token));
                clip.Details = null;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { clip.Detection = null; clip.Details = e.Message; }
            finally { clip.Checking = false; clip.Changed(); }
            if (clip == Current) ShowDecision();
            Counts();
        }

        void FinishScan()
        {
            operation.Dispose();
            operation = null;
            scanning = false;
            UI<ProgressBar>("Progress").Value = 0;
            Label("EmptyList").Text = input == null ? "还没有添加素材" : "未找到可用素材";
            Label("DropTitle").Text = "拖入素材文件夹";
            UpdateBusy();
            ShowDecision();
            if (closing) View.Close();
        }

        async void DetectMissing()
        {
            if (Busy || mode != TrimMode.Auto) return;
            var remaining = items.Where(i => i.Valid && !i.Picture && i.Detection == null).ToArray();
            if (remaining.Length == 0) return;
            scanning = true;
            operation = new CancellationTokenSource();
            UpdateBusy();
            try {
                for (int k = 0; k < remaining.Length && mode == TrimMode.Auto; k++) {
                    Say("检查旧尾版  " + (k + 1) + " / " + remaining.Length);
                    await Detect(remaining[k], operation.Token);
                }
                Say("检查完成");
            }
            catch (OperationCanceledException) { Say("已停止识别，未检查的视频会保留原片"); }
            finally { FinishScan(); }
        }

        void UpdatePlan(Item it)
        {
            it.Mode = mode;
            it.FixedSeconds = fixedSeconds;
            it.HasTail = !it.Picture && tails[(int)it.Kind] != null;
        }
        void Plans()
        {
            foreach (var it in items.Where(i => i.Valid)) { UpdatePlan(it); it.Edit(); }
            Counts();
            ShowDecision();
        }

        void Help()
        {
            MessageBox.Show(View,
                "1　选择文件夹，勾选要导出的素材。图片保留原尺寸。视频按比例适配，宽高比在 0.72 至 0.88 之间的自动转为 4:5。点预览右下角可单独更改。\n\n" +
                "2　每条素材可同时覆盖 1 至 3 个旧标，共用一张新 Logo，大小和位置独立。未识别才用默认角落。点击编号或预览框切换位置，点「＋ 补框」可圈住另一个旧标，误识别时点「移除」。\n\n" +
                "　　开启「柔和遮蔽旧标」可淡化透明处露出的旧标。可拖出画面。框选一个旧标后点「匹配同款」，可以查找其他相同图标。\n\n" +
                "　　手动调整位置或大小后，可将位置套用到同一比例组或全部素材中未定位、未手调的项目。点「恢复自动」可撤销本条手调。\n\n" +
                "3　勾选「底部小字」，输入文字并拖动字号滑块。图片和视频正片会加上居中的黑底白字，长文自动换行。可单独用小字，也可同时加 Logo。新尾版保持原样。\n\n" +
                "4　分别指定新尾版，或从文件夹匹配。自动模式仅在有对应新尾版、且检测到明显静态尾版时裁剪。按 F8 跳到下一条已勾选的待确认视频。\n\n" +
                "　　点「同款剪掉」按各自的切点批量确认。也可先手动调整切点，或点「保留原片」，再将决定应用给其他同款。可用「撤销同款」撤回。\n\n" +
                "5　在底部填写文件名后缀，例如 _LUXI，留空保留原名。点击批量导出。视频保存为 MP4，图片保存为 JPEG 或 PNG。重名自动编号。双击失败的项目查看原因。",
                "映标 · 使用说明", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
