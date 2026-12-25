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
            if (!item.ManualBox) item.Box = Layout.Resolve(item, defaults[(int)item.Kind]);
            item.Edit();
        }

        // Only the source-space hit is stored. Reproject after an output aspect change.
        async Task Identify(Item item, MarkPattern[] extra, CancellationToken token)
        {
            try
            {
                var hit = await Task.Run(() => LogoFinder.Find(item.Source,extra,token), token);
                token.ThrowIfCancellationRequested();
                if (!items.Contains(item)) return;
                item.Found = hit;
                item.ScanError = false;
                item.Analyzed = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                item.ScanError = true;
            }
            ResolveBox(item);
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
            int found = items.Count(i=>i.Valid && i.Found != null && !i.ManualBox);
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
                hidden = true; drawing = true; PaintBox(); return;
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
