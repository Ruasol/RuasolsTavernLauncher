using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using RuasolsTavernClient.Services;

namespace RuasolsTavernClient
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            Log.RotateIfNeeded();
            Log.Info("==== Launcher acildi ====");

            DispatcherUnhandledException += (s, args) =>
            {
                Log.Error("DispatcherUnhandledException", args.Exception);
                MessageBox.Show(
                    "Launcher beklenmeyen bir hata yakaladı fakat kapatılmadı.\n\n" +
                    "Hata: " + args.Exception.GetBaseException().Message + "\n\n" +
                    "Log: " + Log.FilePath,
                    "Ruasol's Tavern - Beklenmeyen Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex) Log.Error("UnhandledException", ex);
                else Log.Error("UnhandledException: " + args.ExceptionObject);
            };

            TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                Log.Error("UnobservedTaskException", args.Exception);
                args.SetObserved();
            };
        }
    }
}
