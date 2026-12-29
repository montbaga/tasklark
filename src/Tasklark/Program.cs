using System.Windows;
using Tasklark.Agents;
using Tasklark.App.Ui;
using Tasklark.Win;

namespace Tasklark.App;

public static class Program
{
    private static readonly string Running = @"Local\Tasklark.Running" + Install.Mark, Show = @"Local\Tasklark.Show" + Install.Mark;

    [STAThread]
    public static int Main(string[] args)
    {
        // Started by a coding agent: only passes its calls on to the app that is running.
        if (args.Contains("--mcp"))
        {
            new McpRelay(Console.OpenStandardInput(), Console.OpenStandardOutput()).RunAsync(default).GetAwaiter().GetResult();
            return 0;
        }

        if (args.Contains("--uninstall")) return Install.Remove();
        // Started from the folder of the zip or by the setup: it moves home, and that one runs.
        if (Install.FromElsewhere(args) is { } done) return done;
#if DEBUG
        // Said to a build that is being tried out, "open Tasklark" starts the installed one, and that one must not take this place for its own.
        _ = (Install.Home, Install.Mark);
        Environment.SetEnvironmentVariable("TASKLARK_INSTALL", null);
#endif

        using var one = new Mutex(true, Running, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Show);
        if (!first)
        {
            show.Set();
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Write("crash", e.ExceptionObject.ToString() ?? ""); Ducker.RestoreNow(); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task", e.Exception.ToString()); e.SetObserved(); };

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log.Write("ui", e.Exception.ToString()); e.Handled = true; };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Tasklark;component/Ui/Styles.xaml", UriKind.Relative) });
        Theme.Start(app);

        using var host = new Host(app);
        var waiting = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(host.Ask), null, Timeout.Infinite, false);
        // A newer Tasklark is being put in its place.
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Install.Quit);
        quit.Reset();
        var quitting = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => app.Dispatcher.BeginInvoke(() => app.Shutdown()), null, Timeout.Infinite, true);
        app.Startup += (_, _) => host.Start(quiet: args.Contains("--quiet") || Startup.IsByWindows, isNew: args.Contains(Install.Updated) ? true : args.Contains(Install.NotUpdated) ? false : null);
        var code = app.Run();
        waiting.Unregister(null);
        quitting.Unregister(null);
        return code;
    }
}
