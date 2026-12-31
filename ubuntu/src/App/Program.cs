using System.Runtime.InteropServices;
using System.Windows;
using Tasklark.Agents;
using Tasklark.Body;
using Tasklark.Win;

namespace Tasklark.App;

public static class Program
{
    public static int Main(string[] args)
    {
        // Started by a coding agent: only passes its calls on to the app that is running.
        if (args.Contains("--mcp"))
        {
            new McpRelay(Console.OpenStandardInput(), Console.OpenStandardOutput()).RunAsync(default).GetAwaiter().GetResult();
            return 0;
        }
        if (args.Contains("--version")) { Console.WriteLine($"Tasklark {DesktopPart.Version}"); return 0; }
        if (args.Contains("--help"))
        {
            Console.WriteLine("tasklark              start it, or open its panel when it runs already\ntasklark --settings   open the settings\ntasklark --stop       stop what it does\ntasklark --quit       end it\ntasklark --mcp        for AI apps: Tasklark's tools over standard input and output");
            return 0;
        }
        if (args.Contains("--uninstall")) return Install.Remove();

        var wish = args.Contains("--settings") ? "settings" : args.Contains("--stop") ? "stop" : args.Contains("--quit") ? "quit" : "ask";
#if DEBUG
        // For trying it out: a request as if it was typed, or with a "/" a page of the settings.
        if (Array.IndexOf(args, "--do") is >= 0 and var at && at + 1 < args.Length) wish = "do " + args[at + 1];
#endif
        var isNew = args.Contains(Install.Updated);
        using var one = isNew ? OnlyOne.Wait(15_000) : OnlyOne.Take();
        if (one is null) return OnlyOne.Tell(wish) ? 0 : 1;
        if (wish is "stop" or "quit") return 0;

        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Write("crash", e.ExceptionObject.ToString() ?? ""); Ducker.RestoreNow(); };
        // An app that closes while it is read is no trouble.
        TaskScheduler.UnobservedTaskException += (_, e) => { if (!e.Exception.Flatten().InnerExceptions.All(x => x is BusException)) Log.Write("task", e.Exception.ToString()); e.SetObserved(); };

        var app = new Application();
        app.Dispatcher.Failed += e => Log.Write("ui", e.ToString());
        using var host = new Host(app);
        void Do(string what)
        {
            switch (what)
            {
                case "ask": host.Ask(); break;
                case "settings": host.OpenSettings(); break;
                case "stop": host.Stop(); break;
                case "quit": host.Quit(); break;
#if DEBUG
                case ['d', 'o', ' ', '/', .. var page]: host.OpenSettings(page); break;
                default: if (what.StartsWith("do ", StringComparison.Ordinal)) host.Run(what[3..]); break;
#endif
            }
        }
        one.Asked += what => app.Dispatcher.BeginInvoke(() => Do(what));
        // Ubuntu shuts down, or the person signs out: what was turned down is turned up again.
        void End(PosixSignalContext signal) { signal.Cancel = true; app.Shutdown(); }
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, End);
        using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, End);
        host.Updater.Updates.Placed += () => app.Dispatcher.BeginInvoke(() => { StartNew(); app.Shutdown(); });

        app.Dispatcher.BeginInvoke(async () =>
        {
            GnomeShell.Here.Listen();
            var quiet = args.Contains("--quiet");
            if (!host.Settings.SetupDone && Install.IsHome && !Startup.IsOn && !quiet) Startup.IsOn = true;
            Pages.Apply(Sight.IsOn);
            var isThere = await DesktopPart.StartAsync();
            host.Start(quiet, isNew ? true : null);
            one.Listen();
            if (!isThere && DesktopPart.Missing is { } missing)
            {
                if (quiet) Tray.Notice(missing);
                else host.OpenSettings("Welcome");
            }
            else if (wish == "settings" || wish.StartsWith("do ", StringComparison.Ordinal)) Do(wish);
            // The new version of the part in the desktop comes with the next sign-in.
            else if (isNew && DesktopPart.Missing is { } rest) Tray.Notice(rest);
        });
        app.Run();
        return 0;
    }

    private static void StartNew()
    {
        try { using var next = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("systemd-run", ["--user", "--collect", "--quiet", "--slice=app.slice", Install.ForAgents, Install.Updated]) { UseShellExecute = false }); }
        catch (System.ComponentModel.Win32Exception e) { Log.Write("update", e.Message); }
    }
}

/// <summary>Whether Chrome and its kin are started so that they tell what is on their pages. Kept in a file of its own, because the settings are those of Windows too.</summary>
public static class Sight
{
    private static string File => Path.Combine(Log.Folder, "no-pages");

    public static bool IsOn
    {
        get => !System.IO.File.Exists(File);
        set
        {
            try
            {
                if (value) System.IO.File.Delete(File);
                else { Directory.CreateDirectory(Log.Folder); System.IO.File.WriteAllText(File, ""); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("pages", e.Message); }
            Pages.Apply(value);
        }
    }
}
