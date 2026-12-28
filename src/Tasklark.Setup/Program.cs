using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Tasklark.Setup;

/// <summary>
/// Tasklark as one download. It unpacks the app into the temp folder and starts it with --setup; the app then puts
/// itself in its place, in the Start menu and on the desktop, as after a double-click in the folder of the zip.
/// A small window shows how far it is meanwhile, because that takes some seconds.
/// </summary>
internal static unsafe class Program
{
    private enum Stage { Unpacking, Placing, Done, Failed }
    private static volatile Stage _stage;
    private static volatile int _percent;
    private static volatile bool _cancelled, _isMarquee;
    private static string _error = "";
    private static int _code;

    [STAThread]
    private static int Main(string[] args)
    {
        // An update: the Tasklark that runs has said what happens, and says so if it goes wrong.
        var isQuiet = args.Contains("--quiet");
        var temp = Path.Combine(Path.GetTempPath(), $"Tasklark-setup-{Guid.NewGuid():N}");
        var worker = new Thread(() => Work(temp, isQuiet ? "--setup --quiet" : "--setup")) { IsBackground = true };
        worker.Start();
        // Without the window, if Windows won't show it, the work still gets done.
        if (!isQuiet) Show();
        worker.Join();
        Remove(temp);
        if (_stage != Stage.Failed) return _code;
        if (isQuiet) return 1;
        MessageBoxW(0, $"Tasklark could not be set up.\n\n{_error}", "Tasklark", 0x10);
        return 1;
    }

    private static void Work(string temp, string how)
    {
        try
        {
            using var file = new FileStream(Environment.ProcessPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using (var zip = new ZipArchive(Payload.In(file), ZipArchiveMode.Read))
            {
                var total = Math.Max(1, zip.Entries.Sum(e => e.Length));
                var done = 0L;
                var root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
                foreach (var entry in zip.Entries)
                {
                    if (_cancelled) { _code = 1; return; }
                    var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                    done += entry.Length;
                    _percent = (int)(done * 100 / total);
                }
            }
            var exe = Directory.EnumerateFiles(temp, "Tasklark.exe", SearchOption.AllDirectories).First();
            _stage = Stage.Placing;
            using var app = Process.Start(new ProcessStartInfo(exe, how) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })!;
            app.WaitForExit();
            // Anything else than 0: the app has said why itself.
            _code = app.ExitCode;
            _stage = Stage.Done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _error = e.Message;
            _stage = Stage.Failed;
        }
    }

    private static void Remove(string temp)
    {
        // The app has just ended, and Windows may hold its files a moment longer.
        for (var i = 0; i < 10 && Directory.Exists(temp); i++)
            try { Directory.Delete(temp, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
    }

    private static void Show()
    {
        fixed (char* title = "Tasklark", heading = "Setting up Tasklark", content = "This takes a few seconds.")
        {
            var config = new Config
            {
                Size = (uint)sizeof(Config),
                Flags = ShowProgress | CallbackTimer | AllowCancel,
                Buttons = CancelButton,
                Title = (nint)title,
                Heading = (nint)heading,
                Content = (nint)content,
                Callback = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint, int>)&OnEvent,
            };
            // 0 or 1 when the file has no icon.
            if (ExtractIconW(0, Environment.ProcessPath!, 0) is > 1 and var icon) { config.Icon = icon; config.Flags |= UseIcon; }
            int button;
            TaskDialogIndirect(&config, &button, null, null);
        }
    }

    [UnmanagedCallersOnly]
    private static int OnEvent(nint window, uint note, nint w, nint l, nint data)
    {
        const uint Clicked = 2, Timer = 4;
        var stage = _stage;
        if (note == Timer)
        {
            if (stage is Stage.Done or Stage.Failed) SendMessageW(window, ClickButton, IdCancel, 0);
            else if (stage == Stage.Unpacking) SendMessageW(window, SetPosition, _percent, 0);
            else if (!_isMarquee)
            {
                _isMarquee = true;
                SendMessageW(window, EnableButton, IdCancel, 0);
                SendMessageW(window, SetMarquee, 1, 0);
                SendMessageW(window, MarqueeOn, 1, 30);
                fixed (char* text = "Putting it in the Start menu and on the desktop.") SendMessageW(window, SetText, ContentText, (nint)text);
            }
        }
        // Unpacking can stop. Once the app moves in, it finishes: 1 keeps the window open.
        else if (note == Clicked && stage is Stage.Unpacking or Stage.Placing)
        {
            if (stage == Stage.Placing) return 1;
            _cancelled = true;
        }
        return 0;
    }

    private const uint UseIcon = 0x2, AllowCancel = 0x8, ShowProgress = 0x200, CallbackTimer = 0x800, CancelButton = 0x8;
    private const uint ClickButton = 0x466, SetMarquee = 0x467, SetPosition = 0x46A, MarqueeOn = 0x46B, SetText = 0x46C, EnableButton = 0x46F;
    private const nint IdCancel = 2, ContentText = 0;

    /// <summary>TASKDIALOGCONFIG, which Windows declares packed.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Config
    {
        public uint Size;
        public nint Parent, Instance;
        public uint Flags, Buttons;
        public nint Title, Icon, Heading, Content;
        public uint ButtonCount;
        public nint ButtonList;
        public int DefaultButton;
        public uint RadioCount;
        public nint RadioList;
        public int DefaultRadio;
        public nint Verification, Expanded, ExpandedLabel, CollapsedLabel, FooterIcon, Footer, Callback, CallbackData;
        public uint Width;
    }

    [DllImport("comctl32.dll")] private static extern int TaskDialogIndirect(Config* config, int* button, int* radio, int* isChecked);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint window, string text, string caption, uint type);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ExtractIconW(nint instance, string file, int index);
}
