using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("映标 FrameMark")]
[assembly: AssemblyDescription("本地视频与图片批处理")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace FrameMark
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                if (Updater.HandleStartup(args)) return;
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var editor = new Editor();
                app.MainWindow = editor.View;
                editor.View.Loaded += delegate {
                    Updater.NotifyReady();
                    try
                    {
                        Cli.Check();
                        if (args.Length == 1 && Directory.Exists(args[0])) editor.Scan(args[0]);
                    }
                    catch (Exception e) { editor.Error(e.Message); }
                };
                app.Run(editor.View);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message + "\n" + e.GetBaseException().Message, "映标 · 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static Window Load()
        {
            Assembly a = Assembly.GetExecutingAssembly();
            using (var source = a.GetManifestResourceStream("Main.xaml"))
            using (var icon = a.GetManifestResourceStream("FrameMark.ico"))
            {
                var window = (Window)XamlReader.Load(source);
                window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var work = SystemParameters.WorkArea;
                window.Width = Math.Min(work.Width, window.Width);
                window.Height = Math.Min(work.Height, window.Height);
                if (work.Width < 1180 || work.Height < 780)
                {
                    window.MinWidth = Math.Min(window.MinWidth, work.Width);
                    window.MinHeight = Math.Min(window.MinHeight, work.Height);
                    window.WindowState = WindowState.Maximized;
                    if (work.Width < 1030 || work.Height < 660)
                        ((FrameworkElement)window.Content).LayoutTransform = new System.Windows.Media.ScaleTransform(
                            Math.Min(work.Width / 1030, work.Height / 660), Math.Min(work.Width / 1030, work.Height / 660));
                }
                return window;
            }
        }
    }
}
