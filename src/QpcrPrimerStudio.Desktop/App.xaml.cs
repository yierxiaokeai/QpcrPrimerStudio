using System.IO;
using System.Windows;

namespace QpcrPrimerStudio.Desktop;
public partial class App : Application
{
    public bool IsIntegrationTest { get; init; }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (IsIntegrationTest) return;
        if (e.Args.Length == 2 && e.Args[0] == "--verify-package")
        {
            try
            {
                await PackageVerification.RunAsync(this, e.Args[1]);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(e.Args[1], ex.ToString());
                Shutdown(1);
            }
            return;
        }
        var logFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QpcrPrimerStudio");
        var errors = new DispatcherErrorReporter(Dispatcher, logFolder,
            message => MessageBox.Show(message, "PrimerStudio", MessageBoxButton.OK, MessageBoxImage.Error));
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            errors.Report(args.Exception);
        };
        var viewModel = new MainViewModel();
        await viewModel.RecoverLastAutoSaveAsync();
        MainWindow = new MainWindow(viewModel); MainWindow.Show();
    }
}
