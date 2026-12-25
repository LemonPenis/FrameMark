using System;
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
        void CheckMarkControls()
        {
            var original=Current;
            var source=original.Source;
            var it=new Item { Source=source, Path=source.Path, Analyzed=true, Enabled=true };
            it.Detected=new[] {
                new LogoHit { X=.06,Y=.07,W=.16,H=.14, Method="测试一" },
                new LogoHit { X=.78,Y=.67,W=.11,H=.18, Method="测试二" }
            };
            MergeDetections(it,false);
            items.Add(it);
            files.SelectedItem=it;
            Pump(()=>preview==null);
            Snapshot("multi-controls",1130,710);
            Assert(it.Marks.Count==2 && it.ActiveMark==0 && it.Placement=="2 个标","two predicted marks");
            var a=it.Marks[0].Box;
            var b=it.Marks[1].Box;
            var frame=UI<Image>("Composite").Source;
            Assert(frame!=null && !it.ManualBox,"multiple preview");
            StartDrag(new Point((b.X+b.W*.5)*surface.Width,(b.Y+b.H*.5)*surface.Height));
            Assert(it.ActiveMark==1 && drag==4 && preview==null,"select another position without rerender");
            MoveBox(down+new Vector(-.05*surface.Width,0));
            FinishDrag();
            Assert(it.ManualBox && it.Marks[0].Box==a && !it.Marks[0].Manual,"independent adjustment");
            var job=it.Plan(logo,tails);
            double earlier=job.Boxes[1].X;
            Box.X-=.01;
            EditBox();
            Assert(job.Boxes.Length==2 && job.Boxes[1].X==earlier,"export plan detached from edits");
            MergeDetections(it,false);
            Assert(it.Marks.Count==2 && it.Marks[1].Box==b && it.ActiveMark==1,"rescan preserves custom mark without duplication");
            ToggleAdd();
            StartDrag(new Point(.47*surface.Width,.12*surface.Height));
            MoveBox(new Point(.60*surface.Width,.30*surface.Height));
            Assert(it.Marks.Count==3 && it.ActiveMark==2 && !Btn("AddTarget").IsEnabled,"drag to add a third");
            CancelMarkEdit();
            Assert(it.Marks.Count==2 && it.ActiveMark==1 && it.Box==b,"cancel new box");
            ToggleAdd();
            StartDrag(new Point(.43*surface.Width,.14*surface.Height));
            MoveBox(new Point(.6*surface.Width,.27*surface.Height));
            FinishDrag();
            adding=drawing=false;
            PaintBox();
            Pump(()=>preview==null);
            Assert(it.Marks.Count==3 && UI<Image>("Composite").Source!=null && foregrounds.All(m=>m.Source!=null),"3 mark preview");
            Check("BlurCheck").IsChecked=false;
            Check("BlurCheck").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(it.Marks.All(m=>!m.Box.Blur),"all masks off");
            Check("BlurCheck").IsChecked=true;
            Check("BlurCheck").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ChooseMark(0);
            RemoveSelected();
            MergeDetections(it,false);
            Assert(it.Marks.Count==2 && it.Marks.All(m=>m.Manual),"rescan preserves removed target");
            Btn("ResetBox").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(it.Marks.Count==2 && !it.Marks.Any(m=>m.Manual) && it.Marks[0].Hit==it.Detected[0],"restore detections");
            files.SelectedItem=original;
            items.Remove(it);
            Counts();
            Pump(()=>preview==null);
        }

        // Optional, real clips supplied locally; only a short excerpt of each
        // is written to the named sample folder. The source remains untouched.
        public void MultiExamples(string logoPath,string dest,string[] paths)
        {
            SetMode(TrimMode.Keep);
            LoadAsset(logoPath,-1);
            Pump(()=>!loadingAsset);
            Assert(logo!=null && logo.Ink!=null,"logo available");
            var token=CancellationToken.None;
            ChooseOutput(dest);
            Label("ImportText").Text="多标示例";
            Field("Suffix").Text="_多标";
            foreach(var path in paths)
            {
                var src=Probe.Read(path,token);
                var it=new Item {Source=src,Path=src.Path,Enabled=true,Analyzed=true};
                it.Detected=LogoFinder.FindAll(src,null,token);
                MergeDetections(it,false);
                items.Add(it);
                Console.WriteLine(it.Name+" "+it.Marks.Count+" marks: "+
                    string.Join(" / ",it.Marks.Select(m=>m.Hit==null ? "default" :
                        m.Hit.Method+" "+(m.Box.X*it.W).ToString("0")+","+(m.Box.Y*it.H).ToString("0"))));
                Assert(it.Marks.Count>=2 && it.Marks.All(m=>m.Hit!=null),"expected multiple automatic matches");
            }
            Plans();
            UpdateBusy();
            Say(FoundInfo());
            int k=0;
            foreach(var it in items)
            {
                files.SelectedItem=it;
                Pump(()=>preview==null);
                Assert(UI<Image>("Composite").Source!=null,Label("FrameNote").Text);
                Snapshot("multimark-"+(++k),1340,823);
            }
            foreach (var it in items.Where(i=>!i.Picture)) it.ManualKeep=Math.Min(5,it.Source.Duration);
            Directory.CreateDirectory(output);
            var task=RunBatch(items.ToArray());
            Pump(()=>task.IsCompleted);
            task.GetAwaiter().GetResult();
            foreach(var it in items)
            {
                Assert(it.Status=="已导出",it.Tip);
                var actual=Probe.Read(it.Details,token);
                Assert(actual.Width==it.W && actual.Height==it.H && (it.Picture ||
                    (Math.Abs(actual.Duration-it.Keep)<.04 && actual.HasAudio==it.Source.HasAudio)),it.Name+" metadata");
            }
        }
    }
}
