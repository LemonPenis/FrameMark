using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        readonly List<MarkPattern> patterns = new List<MarkPattern>();

        void ResolveBox(Item item)
        {
            foreach (var mark in item.Marks)
                if (!mark.Manual) mark.Box = Layout.Resolve(item, defaults[(int)item.Kind], mark.Hit);
            item.Edit();
        }

        static bool SameArea(LogoBox a, LogoBox b)
        {
            double w = Math.Min(a.X+a.W,b.X+b.W)-Math.Max(a.X,b.X);
            double h = Math.Min(a.Y+a.H,b.Y+b.H)-Math.Max(a.Y,b.Y);
            return w>0 && h>0 && w*h > .48*Math.Min(a.W*a.H,b.W*b.H);
        }

        // Keep source-space hits separately from edit boxes. A new match may
        // fill an empty slot but must never duplicate or overwrite a hand edit.
        void MergeDetections(Item it, bool reset)
        {
            var previous = it.SelectedMark;
            var fallback = defaults[(int)it.Kind];
            if (reset) it.Ignored.Clear();
            var list = reset ? new List<LogoTarget>() : it.Marks.Where(m=>m.Manual).ToList();
            var blocked = it.Ignored.Select(h=>Layout.Resolve(it,fallback,h)).ToList();
            foreach (var manual in list)
            {
                blocked.Add(manual.Box);
                if (manual.Hit!=null) blocked.Add(Layout.Resolve(it,fallback,manual.Hit));
            }
            foreach (var hit in it.Detected)
            {
                if (list.Count>=Item.MarkLimit) break;
                var b = Layout.Resolve(it,fallback,hit);
                if (blocked.Any(x=>SameArea(x,b))) continue;
                list.Add(new LogoTarget { Hit=hit, Box=b });
            }
            if (list.Count==0 || (!reset && it.Detected.Length==0 && list.Count<Item.MarkLimit &&
                it.Marks.Any(m=>!m.Manual && m.Hit==null)))
                list.Add(new LogoTarget { Box=fallback.Copy() });
            if (!reset && it.Marks.Count>1)
            {
                // Preserve numbering across rescans when the same regions remain.
                list = list.OrderBy(mark => {
                    int index=it.Marks.FindIndex(old=>old==mark || (!old.Manual && !mark.Manual && SameArea(old.Box,mark.Box)));
                    return index<0 ? Item.MarkLimit : index;
                }).ToList();
            }
            it.Marks.Clear();
            it.Marks.AddRange(list);
            it.ActiveMark = reset ? 0 : Math.Max(0,list.FindIndex(m=>m==previous ||
                (!m.Manual && !previous.Manual && SameArea(previous.Box,m.Box))));
            it.Edit();
        }

        Item pendingMarks;
        async Task Identify(Item item, MarkPattern[] extra, CancellationToken token)
        {
            try
            {
                var hits = await Task.Run(() => LogoFinder.FindAll(item.Source,extra,token), token);
                token.ThrowIfCancellationRequested();
                if (!items.Contains(item)) return;
                item.Detected = hits;
                item.ScanError = false;
                item.Analyzed = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                item.ScanError = true;
            }
            if (Current==item && drag>=0) { pendingMarks = item; return; }
            if (!item.ScanError) MergeDetections(item,false);
            else item.Edit();
            if (Current == item) PaintBox();
        }

        async Task ScanMarks(CancellationToken token, double start, double share)
        {
            var extra = patterns.ToArray();
            var snapshot = items.Where(i=>i.Valid).ToArray();
            int complete = 0;
            var progress = UI<ProgressBar>("Progress");
            for (int k=0;k<snapshot.Length;k+=2)
            {
                token.ThrowIfCancellationRequested();
                var batch = snapshot.Skip(k).Take(2).Where(items.Contains).ToArray();
                Say("定位旧 Logo  " + (k+1) + " / " + snapshot.Length + "    " + snapshot[k].Name);
                await Task.WhenAll(batch.Select(item => Identify(item, extra, token)));
                complete += batch.Length;
                progress.Value = start + share * complete / snapshot.Length;
            }
        }

        string FoundInfo()
        {
            int found = items.Where(i=>i.Valid).Sum(i=>i.Marks.Count(m=>m.Hit!=null && !m.Manual));
            int failed = items.Count(i=>i.ScanError);
            return "定位 " + found + " 个旧标" + (failed > 0 ? "  ·  " + failed + " 个识别失败" : "");
        }

        async void RecheckLogos()
        {
            if (Busy || !items.Any(i=>i.Valid)) return;
            scanning = true;
            operation = new CancellationTokenSource();
            UpdateBusy();
            try {
                await ScanMarks(operation.Token,0,1);
                Say(FoundInfo() + "  ·  已保留手调位置");
            }
            catch (OperationCanceledException) { Say("已停止识别"); }
            catch (Exception e) { Error(e.Message); }
            finally { FinishScan(); }
        }

        void Learn()
        {
            var it = Current;
            var src = UI<Image>("Frame").Source as BitmapSource;
            if (Busy || it == null || preview != null || src == null) return;
            if (!it.ManualBox) {
                Say("先点「框选旧标」，框住原画面中的旧 Logo，再点「匹配同款」");
                adding = false; hidden = true; drawing = true; PaintBox(); return;
            }
            try
            {
                var rgb = new FormatConvertedBitmap(src,PixelFormats.Rgb24,null,0);
                var frame = new ScanFrame { Width = rgb.PixelWidth, Height = rgb.PixelHeight, Rgb = new byte[rgb.PixelWidth*rgb.PixelHeight*3] };
                rgb.CopyPixels(frame.Rgb,frame.Width*3,0);
                var b = it.Box;
                var reference = new MarkMatcher(frame).Learn((int)Math.Round(b.X*frame.Width),(int)Math.Round(b.Y*frame.Height),
                    (int)Math.Round(b.W*frame.Width),(int)Math.Round(b.H*frame.Height));
                if (!Confirm("用当前框内的原画面匹配其他素材？请确保方框紧贴旧 Logo。已手调的位置会保留，样本只在本次运行有效。","匹配同款旧标")) return;
                patterns.Insert(0,reference);
                RecheckLogos();
            }
            catch (Exception e) { Error(e.Message); }
        }
    }
}
