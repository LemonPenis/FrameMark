using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;

namespace FrameMark
{
    internal sealed partial class Editor
    {
        async void CheckUpdate()
        {
            if (Busy || closing) return;
            bool restart = false;
            var token = lifetime.Token;
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            try
            {
                updating = true;
                View.IsEnabled = false;
                Label("UpdateText").Text = "检查中…";
                Say("正在检查 GitHub 发布版本  ·  当前 " + version);
                var release = await Task.Run(() => Updater.Check(token),token);
                if (release == null)
                {
                    Say("已是最新版本  ·  " + version);
                    MessageBox.Show(View,"当前版本 " + version + " 已是最新版本。","映标 · 检查更新",
                        MessageBoxButton.OK,MessageBoxImage.Information);
                    return;
                }
                var next = release.Version.ToString(3);
                if (!Confirm("当前版本 " + version + "，发现新版 " + next + "。\n\n" +
                    "更新将验证发布签名，备份旧程序并重启。原始素材和导出文件保持不变。" +
                    (items.Count > 0 || dirty || logo != null ? "\n本次打开的素材列表和未导出的设置不会保留。" : "") +
                    "\n\n现在更新吗？","映标 · 一键更新"))
                { Say("已取消更新  ·  当前 " + version); return; }

                Label("UpdateText").Text = "更新中…";
                Say("正在下载并验证 " + next + "，完成后将自动重启");
                await Task.Run(() => Updater.Install(release,token),token);
                restart = true;
            }
            catch (Exception ex)
            {
                Say("更新未完成  ·  " + ex.Message);
                Error("更新未完成。\n" + ex.Message);
            }
            finally
            {
                updating = false;
                Label("UpdateText").Text = "检查更新";
                View.IsEnabled = true;
                if (restart) View.Close();
            }
        }
    }
}
