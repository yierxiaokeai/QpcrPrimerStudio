using System.IO;
using System.Windows;
using System.Windows.Threading;
using QpcrPrimerStudio.Desktop;

internal static class DispatcherErrorChecks
{
    internal static int Run(Dispatcher dispatcher, string work)
    {
        int passed = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Console.WriteLine("PASS: " + label); passed++;
        }
        var messages = new List<string>();
        var folder = Path.Combine(work, "dispatcher-errors");
        var reporter = new DispatcherErrorReporter(dispatcher, folder, message =>
        {
            messages.Add(message);
            if (messages.Count != 1) return;
            var dialog = new Window { Width = 100, Height = 60, ShowInTaskbar = false,
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)(() => throw new ProbeError("during-dialog")));
            dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => dialog.Close());
            dialog.ShowDialog();
        });
        void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (e.Exception is not ProbeError) return;
            e.Handled = true; reporter.Report(e.Exception);
        }
        dispatcher.UnhandledException += OnError;
        try
        {
            using (dispatcher.DisableProcessing())
            {
                reporter.Report(new ProbeError("protected-callback"));
                reporter.Report(new ProbeError("same-batch"));
                Check(messages.Count == 0, "Protected callbacks log errors without opening a nested dialog");
            }
            dispatcher.Invoke(DispatcherPriority.SystemIdle, () => { });
            Check(messages.Count == 1 && messages[0].Contains("protected-callback") && messages[0].Contains("2 条"),
                "Multiple queued errors and a dispatcher error during a modal dialog show only one notification");
            dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)(() => throw new ProbeError("after-close")));
            dispatcher.Invoke(DispatcherPriority.SystemIdle, () => { });
            Check(messages.Count == 2 && messages[1].Contains("after-close"),
                "After dismissal, a separate dispatcher error can be reported");
            var log = File.ReadAllText(Path.Combine(folder, "errors.log"));
            Check(new[] { "protected-callback", "same-batch", "during-dialog", "after-close" }.All(log.Contains),
                "Suppressed duplicate notifications still preserve each exception in the diagnostic log");
        }
        finally { dispatcher.UnhandledException -= OnError; }
        return passed;
    }

    private sealed class ProbeError(string message) : Exception(message);
}
