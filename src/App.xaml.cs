using System;
using System.Threading;
using System.Windows;
using Lumis.Core;

namespace Lumis
{
    public partial class App : Application
    {
        static Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Only one instance (two instances could install into the same game at once).
            // After a self-update the old instance may still be closing: wait for it.
            bool updated = Array.IndexOf(e.Args, "--updated") >= 0;
            _single = new Mutex(false, "Lumis.SingleInstance");
            bool first;
            try { first = _single.WaitOne(updated ? 20000 : 0); }
            catch (AbandonedMutexException) { first = true; }
            if (!first) { Shutdown(); return; }
            AppUpdate.CleanupOld();

            DispatcherUnhandledException += (s, ex) =>
            {
                Log.Error("Unhandled: " + ex.Exception);
                MessageBox.Show(Loc.Error(ex.Exception), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) => Log.Error("Fatal: " + ex.ExceptionObject);

            var st = AppSettings.Current;
            Loc.I.SetLanguage(string.IsNullOrEmpty(st.Language) ? Loc.SystemLanguage() : st.Language);
            Log.Info($"{AppInfo.Name} {AppInfo.Version} started on Windows {Environment.OSVersion.Version}, language {Loc.I.Code}, data {AppPaths.Root}");
            base.OnStartup(e);
            new MainWindow().Show();
        }
    }
}
