using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        // A group only ever touches pending suggestions. Each entry can thus be
        // rolled back to automatic mode without restoring unrelated settings.
        readonly Stack<List<Item>> tailHistory = new Stack<List<Item>>();

        void WireReviews()
        {
            Bind("Review", NextReview);
            Bind("NextReview", NextReview);
            Bind("ConfirmGroup", ConfirmSimilar);
            Bind("UndoGroup", UndoSimilar);
            View.PreviewKeyDown += delegate(object sender, KeyEventArgs ev) {
                if (ev.Key != Key.F8 || ev.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) return;
                ev.Handled = true;
                NextReview();
            };
        }

        static bool Pending(Item it)
        {
            return it.Enabled && it.Review;
        }

        void NextReview()
        {
            if (exporting || updating) return;
            var next = items.Skip(files.SelectedIndex + 1).Concat(items).FirstOrDefault(Pending);
            if (next == null) { Say(scanning ? "暂时没有待确认的视频，扫描仍在继续" : "已勾选的素材没有待确认的尾版"); return; }
            files.SelectedItem = next;
            files.ScrollIntoView(next);
            Jump();
        }

        // Compare directly with the reference, never via transitive matches.
        // A manual change transfers only the adjustment from each detected cut.
        Dictionary<Item,double> GroupFor(Item reference)
        {
            var group = new Dictionary<Item,double>();
            if (Busy || mode != TrimMode.Auto || reference == null || !reference.Enabled ||
                reference.Picture || reference.Detection == null || reference.Detection.CutAt <= 0 ||
                reference.Detection.Signature == null || (!reference.ManualKeep.HasValue && !reference.Review)) return group;
            bool preserve = reference.ManualKeep.HasValue && reference.Keep >= reference.Source.Duration;
            double delta = !preserve && reference.ManualKeep.HasValue ? reference.Keep - reference.Detection.CutAt : 0;
            foreach (var it in items)
            {
                if (it == reference || !Pending(it) || it.Detection == null || it.Detection.CutAt <= 0) continue;
                double value = preserve ? it.Source.Duration : it.Detection.CutAt + delta;
                if (value < .1 || (!preserve && value >= it.Source.Duration)) continue;
                if (TailMatcher.Matches(reference.Detection,it.Detection)) group.Add(it,value);
            }
            if (group.Count > 0 && !reference.ManualKeep.HasValue)
                group.Add(reference,reference.Detection.CutAt);
            return group;
        }

        void RefreshReviewActions()
        {
            var it = Current;
            var group = GroupFor(it);
            Show("ConfirmGroup",group.Count != 0);
            while (tailHistory.Count != 0 && tailHistory.Peek().Count == 0) tailHistory.Pop();
            Show("UndoGroup",tailHistory.Count != 0);
            if (tailHistory.Count != 0) Btn("UndoGroup").Content = "撤销同款 (" + tailHistory.Peek().Count + ")";
            if (group.Count == 0) return;
            var button = Btn("ConfirmGroup");
            bool keep = it.ManualKeep.HasValue && it.Keep >= it.Source.Duration;
            button.Content = (keep ? "同款保留" : "同款剪掉") + "  (" + group.Count + ")";
            string action = keep ? "保留这些视频的完整片尾。" :
                "按各自切点剪掉旧尾版，保留你对建议切点的微调。";
            string scope = it.ManualKeep.HasValue ? "仅其他同款" : "含当前视频";
            button.ToolTip = scope + "，共 " + group.Count + " 条，" + action + "\n" +
                string.Join("\n",group.Keys.Take(6).Select(i=>i.Name)) +
                (group.Count > 6 ? "\n另有 " + (group.Count - 6) + " 条" : "") +
                "\n完成后跳到下一个待确认项，可撤销。";
        }

        void ConfirmSimilar()
        {
            var group = GroupFor(Current);
            if (group.Count == 0) return;
            bool preserve = Current.ManualKeep.HasValue && Current.Keep >= Current.Source.Duration;
            foreach (var pair in group)
            {
                pair.Key.ManualKeep = pair.Value;
                pair.Key.Edit();
            }
            tailHistory.Push(group.Keys.ToList());
            dirty = true;
            ShowDecision();
            Counts();
            int remaining = items.Count(Pending);
            if (remaining > 0) NextReview();
            Say("已" + (preserve ? "保留 " : "裁剪 ") + group.Count + " 条同款尾版  ·  " +
                (remaining == 0 ? "已全部确认" : "还剩 " + remaining + " 条待确认"));
        }

        void UndoSimilar()
        {
            if (exporting || updating || tailHistory.Count == 0) return;
            var last = tailHistory.Pop();
            foreach (var it in last) { it.ManualKeep = null; it.Edit(); }
            dirty = true;
            Counts();
            ShowDecision();
            var first = last.FirstOrDefault(i => items.Contains(i) && Pending(i));
            if (first != null) { files.SelectedItem = first; files.ScrollIntoView(first); Jump(); }
            Say("已撤销 " + last.Count + " 条同款操作，保留之后的单独调整");
        }
    }
}
