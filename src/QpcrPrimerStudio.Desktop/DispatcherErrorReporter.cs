using System.IO;
using System.Windows.Threading;

namespace QpcrPrimerStudio.Desktop;

internal sealed class DispatcherErrorReporter(Dispatcher dispatcher, string logFolder, Action<string> showError)
{
    private int errorsInBatch;
    private string? logWarning;

    internal void Report(Exception error)
    {
        // Preserve every stack trace, including errors reported by a nested message loop.
        var warning = DiagnosticLog.TryAppend(logFolder, error);
        logWarning ??= warning;
        if (++errorsInBatch != 1 || dispatcher.HasShutdownStarted) return;

        // A native WPF callback can reach this handler while Dispatcher processing is disabled.
        // Show one notification only after that callback has returned, and keep the gate through dismissal.
        dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try
            {
                var count = errorsInBatch > 1 ? $"（共 {errorsInBatch} 条）" : "";
                showError($"操作失败{count}：{error.Message}\n" +
                    (logWarning ?? $"详细错误已写入：{Path.Combine(logFolder, "errors.log")}"));
            }
            finally { errorsInBatch = 0; logWarning = null; }
        });
    }
}
