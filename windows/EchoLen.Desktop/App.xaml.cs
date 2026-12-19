using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace EchoLen.Desktop
{
    public partial class App : Application
    {
        Mutex instance;
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool first;
            instance = new Mutex(true, "Local\\EchoLen.Desktop.2", out first);
            if (!first) { MessageBox.Show("EchoLen is already running. Press F6 to show its window.", "EchoLen"); Shutdown(); return; }
            var window = new MainWindow(e.Args.Contains("--background"));
            MainWindow = window;
            window.Show();
        }
        protected override void OnExit(ExitEventArgs e)
        {
            if (instance != null) { try { instance.ReleaseMutex(); } catch (ApplicationException) { } instance.Dispose(); }
            base.OnExit(e);
        }
    }
}
