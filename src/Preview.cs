using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        readonly Rectangle[] handles = new Rectangle[4];
        bool hidden, drawing, selectingItem, beforeManual;
        RenderJob lastPreview;
        LogoPlacement[] displayMarks;
        double lastCursor;
        Point down;
        LogoBox before;
        int drag = -1; // 0..3: corners, 4: move, 5: draw

        static Brush BrushOf(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze(); return b;
        }
        void WirePreview()
        {
            WireMarks();
            var overlay = UI<Canvas>("Overlay");
            for (int k = 0; k < 4; k++)
            {
                handles[k] = new Rectangle { Fill = Brushes.White, Stroke = BrushOf("#18765F"), StrokeThickness = 1,
                    Width = 9, Height = 9, RadiusX = 2, RadiusY = 2 };
                overlay.Children.Add(handles[k]);
            }
            UI<Grid>("Viewport").SizeChanged += delegate { Resize(); };
            UI<Canvas>("Timeline").SizeChanged += delegate { Marker(); };
            Bind("Compare", delegate { hidden = !hidden; adding = drawing = false; PaintBox(); });
            Bind("Draw", delegate { drawing = adding || !drawing; adding = false; hidden = drawing; surface.Focus(); PaintBox(); });
            Bind("Format", ChooseShape);
            Bind("SetCut", delegate { SetKeep(seek.Value); });
            Bind("Keep", delegate { if (Current != null) SetKeep(Current.Source.Duration); });
            Bind("ResetCut", () => SetKeep(null));
            Bind("Accept", delegate { if (Current != null && Current.Detection != null) SetKeep(Current.Detection.CutAt); });
            Bind("Jump", Jump);
            Bind("Prev", () => Step(-1));
            Bind("Next", () => Step(1));
            seek.ValueChanged += delegate {
                if (Current == null || Current.Picture || selectingItem) return;
                Current.Cursor = seek.Value;
                ShowTime();
                PaintBox();
            };
            surface.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs ev) {
                if (Current == null || exporting) return;
                surface.Focus();
                StartDrag(ev.GetPosition(surface));
                surface.CaptureMouse();
                ev.Handled = true;
            };
            surface.MouseMove += delegate(object sender, MouseEventArgs ev) {
                Point p = ev.GetPosition(surface);
                if (Current == null || exporting) return;
                int action = drag >= 0 ? drag : Hit(p);
                surface.Cursor = action == 4 ? Cursors.SizeAll : action == 5 ? Cursors.Cross :
                    action == 0 || action == 3 ? Cursors.SizeNWSE : Cursors.SizeNESW;
                if (drag >= 0 && surface.IsMouseCaptured && ev.LeftButton == MouseButtonState.Pressed)
                    MoveBox(p);
            };
            surface.MouseLeftButtonUp += delegate {
                if (drag < 0) return;
                bool done = inserted!=null || (!adding && !hidden);
                surface.ReleaseMouseCapture();
                FinishDrag();
                if (done) drawing=adding=false;
                PaintBox();
            };
            surface.LostMouseCapture += delegate { if (inserted!=null) adding=drawing=false; FinishDrag(); };
            surface.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (Current == null || exporting) return;
                int amount = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
                if (e.Key==Key.Left || e.Key==Key.Right || e.Key==Key.Up || e.Key==Key.Down)
                {
                    if (drag>=0 || adding || drawing) return;
                    PreserveEdgeOffset();
                }
                switch (e.Key)
                {
                    case Key.Up: Box.Y -= (double)amount / Current.H; break;
                    case Key.Down: Box.Y += (double)amount / Current.H; break;
                    case Key.Left: Box.X -= (double)amount / Current.W; break;
                    case Key.Right: Box.X += (double)amount / Current.W; break;
                    case Key.Escape: CancelMarkEdit(); e.Handled=true; return;
                    case Key.Delete: RemoveSelected(); e.Handled=true; return;
                    default: return;
                }
                EditBox();
                e.Handled = true;
            };
        }

        void SelectItem()
        {
            CancelPreview();
            if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
            hidden = drawing = adding = false;
            var it = Current;
            MarkTools(it);
            bool valid = it != null;
            bool video = valid && !it.Picture;
            Show("Empty", !valid);
            Show("Viewport", valid);
            Show("BusyFrame", false);
            Show("TrimPanel", video);
            Show("CanvasTip", !video);
            Label("Position").Text = "导入后逐个识别旧标";
            Label("BoxTip").Text = "可拖出画面边缘，拖动四角缩放。";
            Btn("Learn").IsEnabled = valid && !Busy;
            foreach (var name in new[] { "ResetBox", "ApplyShape", "ApplyAll", "BW", "BH", "Draw", "Compare" })
                UI<FrameworkElement>(name).IsEnabled = valid && !exporting;
            Btn("Format").IsEnabled = video && !exporting;
            Show("Format", video);
            Label("PreviewName").Text = valid ? it.Name : "";
            Label("OutputSize").Text = !valid ? "视频等比适配，空白处用模糊背景补齐" :
                (it.Picture ? "图片  ·  " : "输出  ·  ") + it.W + " × " + it.H +
                (video ? "    等比适配 · 模糊补边" : "    原始尺寸");
            UI<Image>("Frame").Source = null;
            UI<Image>("Composite").Source = null;
            Show("ManualActions", valid && it.ManualBox);
            UpdateNameHint();
            RefreshReviewActions();
            if (!valid) return;
            if (video)
            {
                Btn("Format").Content = (it.Override.HasValue ? "指定" : "自动") + " · " + Layout.Names[(int)it.Kind] + "  ▾";
                selectingItem = true;
                seek.Maximum = it.Source.Duration;
                seek.Value = it.Cursor;
                selectingItem = false;
                ShowTime();
                ShowDecision();
            }
            Resize();
            PaintBox();
        }

        void ChooseShape()
        {
            var it = Current;
            if (it == null || it.Picture) return;
            var menu = new ContextMenu { PlacementTarget = Btn("Format"), Placement = PlacementMode.Bottom };
            for (int i = -1; i < Layout.Count; i++)
            {
                Shape? shape = i == -1 ? (Shape?)null : (Shape)i;
                string caption = shape.HasValue ? Layout.Names[i] + "   " + Layout.SizeText(shape.Value) : "按原片自动选择";
                var item = new MenuItem { Header = caption, IsChecked = it.Override == shape, Padding = new Thickness(8,5,12,5) };
                item.Click += delegate {
                    it.Override = shape;
                    dirty = true;
                    ResolveBox(it);
                    UpdatePlan(it);
                    it.Edit();
                    SelectItem();
                    Counts();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        void CancelPreview()
        {
            if (preview != null) preview.Cancel();
            preview = null;
            lastPreview = null;
        }

        bool SameFrameAndMarks(RenderJob job, double cursor)
        {
            var prev = lastPreview;
            if (prev == null || cursor != lastCursor || prev.Source != job.Source || prev.Logo != job.Logo ||
                prev.Width != job.Width || prev.Height != job.Height) return false;
            if (job.Logo == null) return true;
            if (prev.Boxes.Length!=job.Boxes.Length) return false;
            for (int k=0;k<job.Boxes.Length;k++)
            {
                var a=prev.Boxes[k];
                var b=job.Boxes[k];
                if (a.X!=b.X || a.Y!=b.Y || a.W!=b.W || a.H!=b.H ||
                    a.Blur!=b.Blur || a.Auto!=b.Auto || a.Cover!=b.Cover ||
                    a.OffsetX!=b.OffsetX || a.OffsetY!=b.OffsetY) return false;
            }
            return true;
        }

        async void Fetch(RenderJob job, double cursor, bool paired, bool keepComposite)
        {
            CancelPreview();
            lastPreview = job;
            lastCursor = cursor;
            // Keep the previous line in place while the user types or drags the size slider.
            if (!keepComposite) UI<Image>("Composite").Source = null;
            bool delay = UI<Image>("Frame").Source != null;
            var request = preview = new CancellationTokenSource();
            var token = request.Token;
            try
            {
                Label("FrameNote").Text = "正在获取画面…";
                Show("BusyFrame", !delay);
                if (delay) await Task.Delay(90, token);
                var bytes = await Task.Run(() => Renderer.Preview(job, cursor, token));
                if (token.IsCancellationRequested) return;
                var frame = Bitmap(bytes);
                if (paired)
                {
                    int width = frame.PixelWidth / 2;
                    UI<Image>("Frame").Source = new CroppedBitmap(frame,new Int32Rect(0,0,width,frame.PixelHeight));
                    UI<Image>("Composite").Source = new CroppedBitmap(frame,new Int32Rect(width,0,width,frame.PixelHeight));
                }
                else UI<Image>("Frame").Source = frame;
                Show("BusyFrame", false);
                DisplayLayers(paired);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested)
                {
                    UI<Image>("Composite").Source = null;
                    DisplayLayers(false);
                    Label("FrameNote").Text = e.Message;
                    Show("BusyFrame", true);
                }
            }
            finally
            {
                if (preview == request) preview = null;
                request.Dispose();
            }
        }

        // Draw only the foreground while dragging. The background comes from
        // the renderer so no separate WPF clip or opacity mask can drift.
        void DisplayLayers(bool hasEffects)
        {
            bool composite = !hidden && hasEffects && UI<Image>("Composite").Source != null;
            Show("Frame", !composite);
            Show("Brand", !hidden && hasEffects);
            Show("Composite", composite);
            Show("QuickMarks", !composite && logo != null);
        }

        void Resize()
        {
            if (Current == null) return;
            var area = UI<Grid>("Viewport");
            double scale = Math.Min(area.ActualWidth / Current.W, area.ActualHeight / Current.H);
            if (scale <= 0) return;
            var image = UI<Image>("Frame");
            image.Width = UI<Image>("Composite").Width = surface.Width = Math.Max(1, Math.Round(Current.W * scale));
            image.Height = UI<Image>("Composite").Height = surface.Height = Math.Max(1, Math.Round(Current.H * scale));
            PaintBox();
        }

        void PaintBox()
        {
            var it = Current;
            MarkTools(it);
            Show("ManualActions", it != null && it.ManualBox && !drawing);
            if (it == null) return;
            LogoBox b = it.Box;
            Label("CompareText").Text = hidden ? "显示效果" : "查看原图";
            Btn("Draw").Foreground = Ink(drawing ? "Mint" : "Body");
            Btn("Draw").Content = drawing && !adding ? "取消框选" : "框选旧标";
            Label("Position").Text = adding ? "拖框圈住另一个旧标  ·  Esc 取消" :
                drawing && hidden ? "拖框重选当前位置  ·  Esc 取消" : it.ManualBox ? "手动位置  ·  可拖出画面边缘" :
                it.Found != null ? "已定位  ·  " + it.Found.Method + "  ·  自动覆盖" :
                it.ScanError ? "识别失败  ·  使用默认位置" : it.Analyzed ? "未识别到旧标  ·  使用默认位置" : "等待识别旧标";
            Field("BW").Text = (b.W * 100).ToString("0.##", CultureInfo.InvariantCulture);
            Field("BH").Text = (b.H * 100).ToString("0.##", CultureInfo.InvariantCulture);
            var job = PlanFor(it);
            var marks=displayMarks=LogoGeometry.All(job);
            var mark=marks[it.ActiveMark];
            bool any = job.HasCaption || marks.Any(p => p != null);
            bool sameFrame = SameFrameAndMarks(job, it.Cursor);
            if (!exporting && !closing && (!sameFrame || lastPreview.Caption != job.Caption || lastPreview.CaptionSize != job.CaptionSize))
                Fetch(job, it.Cursor, any, sameFrame && job.HasCaption);
            Label("BoxTip").Text = logo == null ? "选择 Logo 后可预览替换效果" : mark == null ? "Logo 已移出画面，请重新调整" :
                "标识 " + mark.W + " × " + mark.H + " px  ·  " + (b.Blur ? (b.Cover ? "柔和遮蔽" : "轮廓羽化") : "保留原背景");
            Show("Overlay", !hidden && !CaptionOnly);
            Show("Locations", !hidden && !CaptionOnly);
            DisplayLayers(any);
            if (hidden || CaptionOnly || double.IsNaN(surface.Width) || surface.Width < 1) return;
            var overlay = UI<Canvas>("Overlay");
            Canvas.SetLeft(overlay, b.X * surface.Width);
            Canvas.SetTop(overlay, b.Y * surface.Height);
            double w = b.W * surface.Width, h = b.H * surface.Height;
            var outline = UI<Rectangle>("Outline");
            outline.Width = w;
            outline.Height = h;
            DrawLocations(it,marks);
            for (int k = 0; k < 4; k++)
            {
                Canvas.SetLeft(handles[k], k % 2 == 0 ? -4 : w - 4);
                Canvas.SetTop(handles[k], k < 2 ? -4 : h - 4);
            }
        }

        void DrawBrand(LogoPlacement p, Item it, Image image)
        {
            double sx=surface.Width/it.W, sy=surface.Height/it.H;
            Canvas.SetLeft(image,p.X*sx);
            Canvas.SetTop(image,p.Y*sy);
            image.Width = p.W*sx; image.Height = p.H*sy;
        }

        int Hit(Point p)
        {
            if (drawing || hidden) return 5;
            int index=TargetAt(p);
            int hit=HitBox(p,Current.Marks[index].Box);
            return hit==5 && OnArtwork(index,p) ? 4 : hit;
        }

        int HitBox(Point p, LogoBox b)
        {
            double x = p.X - b.X * surface.Width, y = p.Y - b.Y * surface.Height;
            double w = b.W * surface.Width, h = b.H * surface.Height;
            int corner = (x < w/2 ? 0 : 1) + (y < h/2 ? 0 : 2);
            if (Math.Min(Math.Abs(x),Math.Abs(w-x)) <= Math.Min(8,w*.35) && Math.Min(Math.Abs(y),Math.Abs(h-y)) <= Math.Min(8,h*.35))
                return corner;
            return x >= 0 && x <= w && y >= 0 && y <= h ? 4 : 5;
        }
        void MoveBox(Point p)
        {
            if (p==down && inserted==null && before!=null && Box.X==before.X && Box.Y==before.Y &&
                Box.W==before.W && Box.H==before.H) return;
            double x = p.X / surface.Width, y = p.Y / surface.Height;
            double anchorX = down.X / surface.Width, anchorY = down.Y / surface.Height;
            var b = Box;
            if (drag == 4)
            {
                PreserveEdgeOffset();
                b.X = before.X + x - anchorX; b.Y = before.Y + y - anchorY;
            }
            else
            {
                if (drag != 5)
                {
                    anchorX = before.X + (drag % 2 == 0 ? before.W : 0);
                    anchorY = before.Y + (drag < 2 ? before.H : 0);
                }
                else if (Math.Abs(p.X-down.X) < 3 || Math.Abs(p.Y-down.Y) < 3) return;
                if (drag==5 && adding && inserted==null)
                {
                    if (Current.Marks.Count>=Item.MarkLimit) return;
                    inserted=new LogoTarget { Manual=true, Box=new LogoBox { Blur=Box.Blur } };
                    Current.Marks.Add(inserted);
                    Current.ActiveMark=Current.Marks.Count-1;
                    b=Box;
                }
                if (drag==5) { b.Cover=true; b.OffsetX=b.OffsetY=0; }
                b.X = Math.Min(anchorX,x); b.W = Math.Abs(x-anchorX);
                b.Y = Math.Min(anchorY,y); b.H = Math.Abs(y-anchorY);
            }
            EditBox();
        }

        void Step(int direction)
        {
            seek.Value = Layout.Limit((Math.Round(seek.Value * 30) + direction) / 30, 0, seek.Maximum);
        }
        double Candidate(Item item)
        {
            if (item.Keep < item.Source.Duration) return item.Keep;
            return item.Detection != null && item.Detection.CutAt > 0 ? item.Detection.CutAt : 0;
        }
        void Jump()
        {
            var it = Current;
            if (it == null || it.Picture) return;
            double when = Candidate(it);
            seek.Value = when > 0 ? when : Math.Max(0, it.Source.Duration - 5);
        }
        void SetKeep(double? time)
        {
            var it = Current;
            if (it == null || it.Picture) return;
            foreach (var group in tailHistory) group.Remove(it);
            it.ManualKeep = time;
            dirty = true;
            it.Edit();
            ShowDecision();
            Counts();
        }
        void ShowTime()
        {
            Label("Now").Text = Layout.Time(seek.Value);
            Label("Total").Text = Layout.Time(seek.Maximum);
            Btn("SetCut").IsEnabled = seek.Value >= .1 && seek.Value < seek.Maximum;
        }
        void Marker()
        {
            var it = Current;
            if (it == null || it.Picture) return;
            double sec = Candidate(it);
            Show("Flag", sec > 0);
            Canvas.SetLeft(UI<FrameworkElement>("Flag"), UI<Canvas>("Timeline").ActualWidth * sec / it.Source.Duration);
            Btn("Jump").Content = sec > 0 ? "看切点" : "看末 5 秒";
        }
        void ShowDecision()
        {
            var it = Current;
            if (it == null || it.Picture) return;
            bool manual = it.ManualKeep.HasValue;
            double removed = it.Source.Duration - it.Keep;
            string s;
            if (removed > 0)
                s = (manual ? "手动" : mode == TrimMode.Auto ? "自动" : "固定") + "剪掉 " + removed.ToString("0.##") +
                    " 秒  ·  保留至 " + Layout.Time(it.Keep);
            else if (manual || mode == TrimMode.Keep) s = (manual ? "手动" : "批量") + "保留完整原片";
            else if (mode == TrimMode.Fixed) s = "原片过短，已保留";
            else if (it.Detection == null) s = scanning ? "检查中…" : "未检查，保留原片。点击自动识别重试";
            else if (it.Detection.Confident && !it.HasTail) s = "已识别尾版，配好新尾版后自动裁剪";
            else s = it.Detection.Reason;
            Label("Decision").Text = s;
            Label("Decision").ToolTip = s + (it.Detection == null ? "" : "\n" + it.Detection.Reason);
            Label("Decision").Foreground = it.Review ? Brushes.SandyBrown : Ink("Mint");
            Btn("ResetCut").IsEnabled = manual;
            Show("Accept", !manual && mode == TrimMode.Auto && it.Detection != null && it.Detection.CutAt > 0 && removed == 0);
            Marker();
        }
    }
}
