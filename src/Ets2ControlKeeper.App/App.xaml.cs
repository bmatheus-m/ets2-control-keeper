using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Ets2ControlKeeper.App;

public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Ets2ControlKeeper",
        "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrashLog(args.ExceptionObject as Exception);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);
        e.Handled = true;
        try
        {
            MessageBox.Show(
                "Ocorreu um erro inesperado no ETS2 Control Keeper:\n\n" + e.Exception.Message + "\n\nDetalhes salvos em:\n" + CrashLogPath,
                "ETS2 Control Keeper",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // melhor esforço
        }

        Shutdown(1);
    }

    private static void WriteCrashLog(Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(
                CrashLogPath,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // melhor esforço
        }
    }
}
