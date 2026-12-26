using System.Windows;
using Tasklark.Agents;
using Tasklark.App.Ui;
using Tasklark.Win;

namespace Tasklark.App;

public static class Program
{
    private const string Running = @"Local\Tasklark.Running", Show = @"Local\Tasklark.Show";

    [STAThread]
    public static int Main(string[] args)
    {
        // Started by a coding agent: only passes its calls on to the app that is running.
        if (args.Contains("--mcp"))
        {
            new McpRelay(Console.OpenStandardInput(), Console.OpenStandardOutput()).RunAsync(default).GetAwaiter().GetResult();
            return 0;
        }

        using var one = new Mutex(true, Running, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Show);
        if (!first)
        {
            show.Set();
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("crash", e.ExceptionObject.ToString() ?? "");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task", e.Exception.ToString()); e.SetObserved(); };

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log.Write("ui", e.Exception.ToString()); e.Handled = true; };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Tasklark;component/Ui/Styles.xaml", UriKind.Relative) });
        Theme.Start(app);

        using var host = new Host(app);
        var waiting = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(host.Ask), null, Timeout.Infinite, false);
        app.Startup += (_, _) => host.Start(quiet: args.Contains("--quiet"));
        var code = app.Run();
        waiting.Unregister(null);
        return code;
    }
}
