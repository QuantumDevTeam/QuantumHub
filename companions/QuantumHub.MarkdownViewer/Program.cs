// #<UNRV>
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace QuantumHub.MarkdownViewer;

/// <summary>Вход в программу.</summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] arguments)
    {
        var options = LaunchOptions.Parse(arguments);
        // Проводник запускает программу в папке документа. Стоять в ней незачем: её тогда не удалить.
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        using var instance = new SingleInstance(options.Paths.Data);
        if (instance.HandOver(options.File)) return;

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parameters =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(options, instance);
        });
    }
}
