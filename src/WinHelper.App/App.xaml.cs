using System.IO;
using System.Windows;
using WinHelper.Core;

namespace WinHelper.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageBox.Show($"Sorry, something went wrong in the app. Close it and open it again.\n\nDetails: {args.Exception.Message}", "WinHelper");
        };
        var folder = Path.GetDirectoryName(Environment.ProcessPath)!;
        new MainWindow(HelperConfig.Load(Path.Combine(folder, HelperConfig.FileName))).Show();
    }
}
