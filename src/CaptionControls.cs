using System;
using System.Windows.Controls;
using System.Windows.Media;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        const int CaptionLimit = 300;
        bool CaptionEnabled { get { return Check("CaptionEnabled").IsChecked == true; } }
        bool CaptionOnly { get { return CaptionEnabled && logo == null; } }
        string CaptionText { get { return Field("CaptionText").Text.Replace("\r\n", "\n").Trim(); } }
        int CaptionSize { get { return (int)Math.Round(UI<Slider>("CaptionSize").Value); } }

        // Snapshot the batch settings on the UI thread for both preview and export.
        RenderJob PlanFor(Item item)
        {
            var job = item.Plan(logo, tails);
            if (CaptionEnabled)
            {
                string text = CaptionText;
                if (text.Length > 0 && text.Length <= CaptionLimit)
                {
                    job.Caption = text;
                    job.CaptionSize = CaptionSize;
                }
            }
            return job;
        }

        void WireCaption()
        {
            var enabled = Check("CaptionEnabled");
            enabled.Checked += delegate { ToggleCaption(true); };
            enabled.Unchecked += delegate { ToggleCaption(false); };
            Field("CaptionText").TextChanged += delegate { if (CaptionEnabled) RefreshCaption(); };
            UI<Slider>("CaptionSize").ValueChanged += delegate { if (CaptionEnabled) RefreshCaption(); };
        }

        void ToggleCaption(bool enabled)
        {
            Show("CaptionOptions", enabled);
            ShowLogoTools();
            RefreshCaption();
            if (enabled)
            {
                Field("CaptionText").Focus();
                UI<StackPanel>("CaptionOptions").BringIntoView();
            }
        }

        void ShowLogoTools()
        {
            bool edit = !CaptionOnly;
            if (!edit) hidden = drawing = adding = false;
            foreach (string key in new[] { "LogoOptions", "ResetBox", "Draw", "Learn" }) Show(key, edit);
            surface.IsHitTestVisible = surface.Focusable = edit;
        }

        void RefreshCaption()
        {
            int count = CaptionText.Length;
            Label("CaptionValue").Text = CaptionSize + " px";
            Show("CaptionPlaceholder", Field("CaptionText").Text.Length == 0);
            Label("CaptionCount").Text = count > CaptionLimit ? "请缩短至 " + CaptionLimit + " 字" : count + " / " + CaptionLimit;
            Label("CaptionCount").Foreground = count > CaptionLimit ? Brushes.LightSalmon : Ink("Dim");
            // Do not reset detected positions, trim decisions or scan errors while typing.
            foreach (var item in items)
                if (item.Valid && !string.IsNullOrEmpty(item.Status)) item.Edit();
            hidden = drawing = adding = false;
            PaintBox();
        }

        bool ValidateCaption()
        {
            if (!CaptionEnabled) return true;
            int count = CaptionText.Length;
            if (count > 0 && count <= CaptionLimit) return true;
            Error(count == 0 ? "请输入底部小字，或取消勾选「底部小字」。" : "请将底部小字缩短至 " + CaptionLimit + " 字以内。");
            Field("CaptionText").Focus();
            return false;
        }
    }
}
