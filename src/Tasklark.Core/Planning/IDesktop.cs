namespace Tasklark;

public sealed record StepResult(bool Ok, string? Problem = null)
{
    public static readonly StepResult Done = new(true);
    public static StepResult Failed(string problem) => new(false, problem);
    /// <summary>Done, and how it ended up: "Volume 60 %".</summary>
    public static StepResult Told(string note) => new(true) { Note = note };
    public string? Note { get; init; }
}

/// <summary>A line of text on the picture of a window.</summary>
public sealed record TextLine(string Text, Box Bounds);

/// <summary>A short name to write on a picture, and where.</summary>
public sealed record Mark(string Name, Box Bounds);

/// <summary>A command in the menu bar of a classic app: "File", "Save as".</summary>
public sealed record MenuCommand(IReadOnlyList<string> Path, uint Id, bool Enabled);

/// <summary>The PC as Tasklark sees it. Made up in the tests.</summary>
public interface IDesktop
{
    /// <summary>The window the person works in; never one of Tasklark's own.</summary>
    WindowInfo? FrontWindow();
    WindowInfo? WindowOf(string app);
    /// <summary>Whether a control is still there as it was read, without reading the window again. False when in doubt.</summary>
    bool IsStill(Element element);
    /// <summary>The windows a person can see, the front one first.</summary>
    IReadOnlyList<WindowInfo> Windows();
    ScreenState Read(WindowInfo window);
    /// <summary>What the menu bar has to offer, without opening it. Empty for apps with a bar of their own.</summary>
    IReadOnlyList<MenuCommand> Menus(WindowInfo window);
    Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window);
    /// <summary>As a JPEG, with the marks written on it.</summary>
    byte[]? Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks = null);
    /// <summary>Where the mouse was last outside Tasklark's own windows.</summary>
    (int X, int Y) Pointer();
    /// <summary>True while Windows asks for a password or an administrator: no step is done then.</summary>
    bool IsSystemPromptShowing();
    /// <summary>
    /// Whether opening this entry of the file manager starts a program. The list may hide the end of a name, so
    /// the folder itself is asked; true when it can't be told.
    /// </summary>
    bool StartsProgram(WindowInfo window, string entry) => false;
    /// <summary>The path of "documents" or "desktop"; without a name that of the folder in front, or the desktop.</summary>
    string? FolderOf(string? name, WindowInfo? front) => null;
    /// <summary>A folder or a document by its name, near the one given or where people keep such things.</summary>
    string? FindFile(string name, bool isFolder, string? near) => null;
    /// <summary>The same for what is to be moved or deleted: only in `folder`, or else in the folder in front and right in those places, and by no more than its very name.</summary>
    string? Exactly(string name, bool isFolder, string? folder, string? near) => null;
    /// <summary>All that stands in a field; null when it doesn't say.</summary>
    string? TextOf(Element field) => field.Value;
    /// <summary>Whether something plays, or was paused, that Windows can control.</summary>
    bool HasPlayer => false;
    bool IsPlaying => false;
    /// <summary>Whether Windows lets Tasklark turn this radio ("Bluetooth", "Wi-Fi") on and off by itself.</summary>
    bool CanSwitch(string radio) => false;
    /// <summary>The browser that was used last, by the name Tasklark uses for it; null when nobody can tell.</summary>
    string? LastBrowser() => null;
    /// <summary>`screen` is the reading the step was planned on.</summary>
    Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct);
    /// <summary>Waits for the window to come to rest and returns the one in front then.</summary>
    Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct);
}
