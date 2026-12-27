using System;
using System.Threading;
using System.Windows;

namespace H3ModLoader
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            SelfUpdate.After(args);
            bool first; using (var one = new Mutex(true, @"Local\H3ModLoader2", out first)) using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\H3ModLoader2.Wake"))
            {
                if (!first) { wake.Set(); return; }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.DispatcherUnhandledException += (o, a) => { a.Handled = true; MessageBox.Show(a.Exception.Message, "H3 Mod Loader"); };
                var ui = new Ui(new Engine(Store.DefaultDir())); ThreadPool.RegisterWaitForSingleObject(wake, (o, t) => ui.Wake(), null, -1, false); ui.W.Show(); ui.Begin(); SelfUpdate.Clear(SelfUpdate.Me); app.Run();
            }
        }
    }
}
