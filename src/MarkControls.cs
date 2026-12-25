using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        readonly Button[] tabs = new Button[Item.MarkLimit];
        readonly Border[] numbers = new Border[Item.MarkLimit];
        readonly Rectangle[] guides = new Rectangle[Item.MarkLimit];
        readonly Image[] foregrounds = new Image[Item.MarkLimit];
        bool adding;
        int previousIndex;
        LogoTarget inserted;

        void WireMarks()
        {
            for (int k=0;k<tabs.Length;k++)
            {
                int index=k;
                var tab=tabs[k]=new Button {
                    Style=(Style)View.FindResource("Mini"), Content=(k+1).ToString(),
                    Width=30, Padding=new Thickness(0), Margin=new Thickness(0,0,4,0)
                };
                tab.Click += delegate { ChooseMark(index); };
                UI<StackPanel>("TargetTabs").Children.Add(tab);
                var guide=guides[k]=new Rectangle {
                    Stroke=Brushes.White, StrokeThickness=1.2,
                    StrokeDashArray=new DoubleCollection(new double[]{3,3}), Opacity=.84
                };
                var label=numbers[k]=new Border {
                    CornerRadius=new CornerRadius(4), Width=18, Height=18,
                    Child=new TextBlock { Text=(k+1).ToString(), FontSize=11, FontWeight=FontWeights.Bold,
                        HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center }
                };
                UI<Canvas>("Locations").Children.Add(guide);
                UI<Canvas>("Locations").Children.Add(label);
                if (k==0) foregrounds[0]=UI<Image>("Mark");
                else
                {
                    var image=foregrounds[k]=new Image { Stretch=Stretch.Fill };
                    RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                    UI<Canvas>("QuickMarks").Children.Add(image);
                }
            }
            Bind("AddTarget", ToggleAdd);
            Bind("RemoveTarget", RemoveSelected);
        }

        void ToggleAdd()
        {
            if (Current==null || exporting || Current.Marks.Count>=Item.MarkLimit) return;
            adding = !adding;
            hidden = drawing = adding;
            surface.Focus();
            PaintBox();
        }

        void ChooseMark(int index)
        {
            if (Current==null || exporting || index<0 || index>=Current.Marks.Count) return;
            Current.ActiveMark=index;
            adding=hidden=drawing=false;
            surface.Focus();
            PaintBox();
        }

        void RemoveSelected()
        {
            var it=Current;
            if (it==null || exporting || it.Marks.Count<2 || drag>=0) return;
            if (it.Found!=null) it.Ignored.Add(it.Found);
            it.Marks.RemoveAt(it.ActiveMark);
            it.ActiveMark=Math.Min(it.ActiveMark,it.Marks.Count-1);
            dirty=true;
            it.Edit();
            ChooseMark(it.ActiveMark);
            Say("已移除一个位置，可点「恢复自动」还原识别结果");
        }

        void MarkTools(Item it)
        {
            Show("MarkTools",it!=null);
            if (it==null) return;
            int count=it.Marks.Count;
            Btn("AddTarget").IsEnabled=count<Item.MarkLimit && !exporting;
            Btn("AddTarget").Content=adding ? "取消" : "＋ 补框";
            Btn("RemoveTarget").IsEnabled=count>1 && !exporting && !adding;
            for (int i=0;i<tabs.Length;i++)
            {
                bool active=i==it.ActiveMark;
                tabs[i].Visibility=i<count ? Visibility.Visible : Visibility.Collapsed;
                if (i>=count) continue;
                var t=it.Marks[i];
                tabs[i].ToolTip="位置 " + (i+1) + "  ·  " + (t.Manual ? "手动" : t.Hit==null ? "默认" : t.Hit.Method);
                tabs[i].Background=BrushOf(active ? "#214640" : "#282E39");
                tabs[i].Foreground=Ink(active ? "Mint" : "Body");
                tabs[i].BorderBrush=active ? BrushOf("#387D70") : Brushes.Transparent;
            }
        }

        void DrawLocations(Item it,LogoPlacement[] marks)
        {
            double w=surface.Width,h=surface.Height;
            for (int i=0;i<tabs.Length;i++)
            {
                bool present=i<marks.Length, active=it.ActiveMark==i;
                var image=foregrounds[i];
                image.Visibility=present && marks[i]!=null ? Visibility.Visible : Visibility.Collapsed;
                if (i!=0) image.Source=foregrounds[0].Source;
                var guide=guides[i];
                var label=numbers[i];
                guide.Visibility=present && !active ? Visibility.Visible : Visibility.Collapsed;
                label.Visibility=present && marks.Length>1 ? Visibility.Visible : Visibility.Collapsed;
                if (!present) continue;
                if (marks[i]!=null) DrawBrand(marks[i],it,image);
                var box=it.Marks[i].Box;
                double x=box.X*w, y=box.Y*h;
                Canvas.SetLeft(guide,x);
                Canvas.SetTop(guide,y);
                guide.Width=box.W*w; guide.Height=box.H*h;
                label.Background=active ? Ink("Mint") : BrushOf("#ED202632");
                ((TextBlock)label.Child).Foreground=active ? BrushOf("#102B26") : Brushes.White;
                Point point=LabelOrigin(i);
                Canvas.SetLeft(label,point.X); Canvas.SetTop(label,point.Y);
            }
        }

        Point LabelOrigin(int index)
        {
            var b=Current.Marks[index].Box;
            double x=b.X*surface.Width, y=b.Y*surface.Height, right=x+b.W*surface.Width;
            var mark=displayMarks!=null && index<displayMarks.Length ? displayMarks[index] : null;
            if (mark!=null)
            {
                x=Math.Min(x,mark.X*surface.Width/Current.W);
                y=Math.Min(y,mark.Y*surface.Height/Current.H);
                right=Math.Max(right,(mark.X+mark.W)*surface.Width/Current.W);
            }
            if (y>=22) { x=b.X*surface.Width; y-=22; }
            else if (x>=22) { x-=22; y+=3; }
            else { x=right+5; y+=3; }
            return new Point(Layout.Limit(x,0,Math.Max(0,surface.Width-18)),Layout.Limit(y,0,Math.Max(0,surface.Height-18)));
        }

        int TargetAt(Point p)
        {
            var it=Current;
            if (hidden || drawing || it.Marks.Count==1) return it.ActiveMark;
            for (int k=0;k<it.Marks.Count;k++)
                if (new Rect(LabelOrigin(k),new Size(18,18)).Contains(p)) return k;
            if (HitBox(p,Box)!=5) return it.ActiveMark;
            for (int k=it.Marks.Count-1;k>=0;k--)
                if (HitBox(p,it.Marks[k].Box)!=5) return k;
            for (int k=it.Marks.Count-1;k>=0;k--)
                if (OnArtwork(k,p)) return k;
            return it.ActiveMark;
        }

        bool OnArtwork(int index, Point p)
        {
            if (displayMarks==null || index>=displayMarks.Length || displayMarks[index]==null || logo==null) return false;
            var pos=displayMarks[index];
            return new Rect(pos.X,pos.Y,pos.W,pos.H).Contains(
                new Point(p.X*Current.W/surface.Width,p.Y*Current.H/surface.Height));
        }

        void StartDrag(Point point)
        {
            down=point;
            var it=Current;
            previousIndex=it.ActiveMark;
            inserted=null;
            int target=TargetAt(point);
            if (target!=it.ActiveMark) ChooseMark(target);
            drag=Hit(down);
            // A badge click selects the target rather than starting a new box.
            if (!drawing && !hidden && it.Marks.Count>1 && drag==5 &&
                new Rect(LabelOrigin(it.ActiveMark),new Size(18,18)).Contains(point)) drag=4;
            before=Box.Copy();
            beforeManual=it.ManualBox;
        }

        void PreserveEdgeOffset()
        {
            if (!Box.Auto || displayMarks==null || Current.ActiveMark>=displayMarks.Length) return;
            var mark=displayMarks[Current.ActiveMark];
            if (mark==null) return;
            Box.OffsetX=(mark.X + mark.W*.5)/Current.W - Box.X - Box.W*.5;
            Box.OffsetY=(mark.Y + mark.H*.5)/Current.H - Box.Y - Box.H*.5;
        }

        void CancelMarkEdit()
        {
            if (drag>=0 && inserted!=null)
            {
                Current.Marks.Remove(inserted);
                Current.ActiveMark=previousIndex;
                Current.Edit();
            }
            else if (drag>=0)
            {
                Current.Box=before;
                Current.ManualBox=beforeManual;
                Current.Changed();
            }
            if (drawing) hidden=false;
            drawing=adding=false;
            surface.ReleaseMouseCapture();
            FinishDrag();
            PaintBox();
        }

        void FinishDrag()
        {
            drag=-1;
            inserted=null;
            if (pendingMarks!=null)
            {
                var it=pendingMarks;
                pendingMarks=null;
                if (!it.ScanError && items.Contains(it)) MergeDetections(it,false);
                if (it==Current) PaintBox();
            }
        }
    }
}
