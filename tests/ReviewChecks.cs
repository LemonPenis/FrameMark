using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        // Optional, read-only validation with real clips supplied on the command line.
        public void ReviewExample(string[] paths)
        {
            foreach (var path in paths)
            {
                var m = Probe.Read(path,CancellationToken.None);
                var row = new Item { Path = path, Source = m, Enabled = true, Box = Layout.Initial(Layout.Type(m)),
                    Detection = TailDetector.Detect(m,CancellationToken.None), Analyzed = true };
                row.Found = LogoFinder.Find(m,null,CancellationToken.None);
                ResolveBox(row);
                items.Add(row);
            }
            Btn("Import").ToolTip = "预览示例";
            Label("ImportText").Text = "尾版确认示例";
            Plans();
            UpdateBusy();
            NextReview();
            Pump(()=>preview==null);
            var group=GroupFor(Current);
            Console.WriteLine("Checked " + items.Count(Pending) + ", group " + group.Count);
            foreach(var i in items) Console.WriteLine(i.Name + " " + i.Detection.CutAt + " " + group.ContainsKey(i));
            Assert(Current != null && group.Count >= 2 && items.Count(Pending) > group.Count,"real clip group and outlier");
            Snapshot("同款确认",1340,823);
            Snapshot("同款窄窗",1030,615);
            var before=Current;
            SetKeep(Current.Detection.CutAt);
            Assert(GroupFor(Current).Count==group.Count-1,"remaining matches");
            ConfirmSimilar();
            Pump(()=>preview==null);
            Assert(Current!=before && Current.Review && group.All(p=>p.Key.Keep==p.Value),"group application and advance");
            Snapshot("同款确认后",1340,823);
            UndoSimilar();
            Assert(before.ManualKeep.HasValue && items.Count(Pending)==items.Count-1,"restore other items only");
        }

        void ReviewChecks()
        {
            var first=items[0];
            var other=items[4];
            var detected=first.Detection;
            var uncertain=other.Detection;
            var sig=TailMatchChecks.Sample();
            var duplicate=new Item { Source=first.Source, Path=first.Path, Box=first.Box.Copy(),
                Enabled=true, Detection=new TailResult{ Signature=sig, CutAt=6, Reason="第三条" } };
            items.Add(duplicate);
            first.Detection=new TailResult{ Signature=sig, CutAt=8, Reason="第一条" };
            other.Detection=new TailResult{ Signature=sig, CutAt=4, Reason="第二条" };
            Plans();
            Assert(GroupFor(first).Count==3,"includes current pending suggestion");
            duplicate.Enabled=false;
            Counts();
            Assert(GroupFor(first).Count==2,"skip unchecked");
            NextReview();
            Assert(Current==other && seek.Value==4,"next pending jumps directly to its cut");
            NextReview();
            Assert(Current==first && seek.Value==8,"wrap pending navigation");
            ConfirmSimilar();
            Assert(first.Keep==8 && other.Keep==4 && !duplicate.ManualKeep.HasValue,"each uses its own cut");
            UndoSimilar();
            Assert(first.Review && other.Review,"undo pending group");
            files.SelectedItem=first;
            duplicate.Enabled=true;
            SetKeep(7.75);
            Assert(GroupFor(first).Count==2,"manual reference excluded");
            ConfirmSimilar();
            Assert(first.Keep==7.75 && other.Keep==3.75 && duplicate.Keep==5.75,"relative adjustment");
            files.SelectedItem=duplicate;
            SetKeep(5);
            UndoSimilar();
            Assert(first.Keep==7.75 && duplicate.Keep==5 && other.Review,"undo protects later manual edits");
            files.SelectedItem=first;
            SetKeep(first.Source.Duration);
            ConfirmSimilar();
            Assert(other.Keep==other.Source.Duration && !other.Review && duplicate.Keep==5,"group keep and protect decisions");
            UndoSimilar();
            items.Remove(duplicate);
            first.ManualKeep=other.ManualKeep=null;
            first.Detection=detected;
            other.Detection=uncertain;
            files.SelectedItem=first;
            Plans();
            Pump(()=>preview==null);
        }
    }
}
