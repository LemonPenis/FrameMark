using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        async void Export()
        {
            if (Busy) return;
            var selected = items.Where(i => i.Enabled && i.Valid).ToArray();
            if (selected.Length == 0) { Error("请勾选要处理的素材。"); return; }
            if (!ValidateCaption()) return;
            if (logo == null && !CaptionEnabled) { Error("请先选择 Logo 图片，或勾选「底部小字」并输入文字。"); return; }
            if (logo != null && !File.Exists(logo.Path)) { Error("找不到 Logo 文件，请重新选择。"); return; }
            string suffix = Field("Suffix").Text;
            try
            {
                foreach (var item in selected) Batch.FileName(item.Source, suffix);
            }
            catch (ArgumentException e)
            {
                Error(e.Message);
                Field("Suffix").Focus();
                return;
            }
            var videos = selected.Where(i => !i.Picture).ToArray();
            var warnings = new List<string>();
            if (logo != null && selected.Any(i=>i.Marks.Any(m=>!m.Manual) && (!i.Analyzed || i.ScanError))) warnings.Add("部分素材未完成旧标识别，将按当前预览位置导出。");
            int review = videos.Count(i => i.Review);
            int uncheckedCount = videos.Count(i => i.Detection == null && !i.ManualKeep.HasValue && i.Mode == TrimMode.Auto);
            var missing = videos.Where(i => !i.HasTail).Select(i => Layout.Names[(int)i.Kind]).Distinct().ToArray();
            if (review > 0) warnings.Add(review + " 个待确认的片尾将保留原片。");
            if (uncheckedCount > 0) warnings.Add(uncheckedCount + " 个未识别的视频将保留原片。");
            if (missing.Length != 0 && (mode != TrimMode.Keep || tails.Any(t=>t!=null))) warnings.Add(string.Join("、", missing) + "未配置尾版，这些视频不会拼接新尾版。");
            if (videos.Any(i => !i.HasTail && i.Keep < i.Source.Duration)) warnings.Add("部分视频设置了手动或固定裁剪，裁掉后没有新尾版。");
            if (videos.Any(i => i.HasTail && !File.Exists(tails[(int)i.Kind].Path)))
            { Error("找不到已选的尾版文件，请重新选择。"); return; }
            if (warnings.Count > 0 && !Confirm(string.Join("\n", warnings) + "\n\n仍要导出 " + selected.Length + " 个素材吗？", "请检查尾版设置")) return;
            try { Directory.CreateDirectory(output); }
            catch (Exception e) { Error("无法创建输出目录。\n" + e.Message); return; }
            ShowOutput();
            await RunBatch(selected, suffix);
        }

        async Task RunBatch(Item[] selected, string suffix = null)
        {
            if (suffix == null) suffix = Field("Suffix").Text;
            exporting = true;
            operation = new CancellationTokenSource();
            var token = operation.Token;
            var progress = UI<ProgressBar>("Progress");
            int success = 0, failed = 0;
            progress.Value = 0;
            CancelPreview();
            Show("BusyFrame", false);
            foreach (var it in selected) it.Edit();
            UpdateBusy();
            try
            {
                for (int k = 0; k < selected.Length; k++)
                {
                    if (token.IsCancellationRequested) break;
                    var item = selected[k];
                    var job = PlanFor(item);
                    int index = k;
                    var update = new Progress<double>(fraction => {
                        if (!exporting || token.IsCancellationRequested || item.Status != "导出中") return;
                        progress.Value = (index + fraction) / selected.Length;
                        Say("导出 " + (index+1) + " / " + selected.Length + "    " + fraction.ToString("P0") + "   " + item.Name);
                    });
                    item.Status = "导出中"; item.Changed();
                    Say("导出 " + (k+1) + " / " + selected.Length + "   " + item.Name);
                    try
                    {
                        item.Details = await Task.Run(() => Batch.Write(job, output, suffix, ((IProgress<double>)update).Report, token));
                        item.Status = "已导出";
                        success++;
                    }
                    catch (OperationCanceledException)
                    {
                        item.Status = "已停止";
                        item.Changed();
                        break;
                    }
                    catch (Exception e)
                    {
                        item.Failed = true;
                        item.Status = "导出失败";
                        item.Details = e.Message;
                        failed++;
                    }
                    item.Changed();
                    progress.Value = (k+1.0) / selected.Length;
                }
            }
            finally
            {
                Say((token.IsCancellationRequested ? "已停止" : "导出完成") + "  ·  成功 " + success + " 个" +
                    (failed > 0 ? "  ·  失败 " + failed + " 个，双击查看原因" : ""));
                operation.Dispose();
                operation = null;
                exporting = false;
                UpdateBusy();
                if (closing) View.Close();
                else if (Current != null) PaintBox();
            }
        }
    }
}
