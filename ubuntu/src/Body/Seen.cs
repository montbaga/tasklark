namespace Tasklark.Body;

/// <summary>A part of a window: the app that has it, and its address there. It stays the same for as long as the part exists.</summary>
public sealed record Node(string App, string Path)
{
    public string Id => App + Path;
    public bool IsNone => Path.Length == 0 || Path.EndsWith("/null", StringComparison.Ordinal);
}

/// <summary>What the desktop calls the parts of a window, by their numbers.</summary>
internal enum Kind
{
    Alert = 2, CheckBox = 7, CheckMenuItem = 8, ColumnHeader = 10, ComboBox = 11, Dialog = 16, Frame = 23, Icon = 26, Image = 27, Label = 29, List = 31, ListItem = 32, Menu = 33, MenuBar = 34, MenuItem = 35,
    PageTab = 37, Panel = 39, PasswordText = 40, PopupMenu = 41, PushButton = 43, RadioButton = 44, RadioMenuItem = 45, RowHeader = 47, ScrollBar = 48, ScrollPane = 49, Slider = 51, SpinButton = 52, StatusBar = 54,
    TableCell = 56, TableColumnHeader = 57, TableRowHeader = 58, Terminal = 60, Text = 61, ToggleButton = 62, ToolTip = 64, Window = 69, Paragraph = 73, Application = 75, Autocomplete = 76, EditBar = 77, Entry = 79,
    Caption = 81, DocumentFrame = 82, Heading = 83, Section = 85, Link = 88, TableRow = 90, TreeItem = 91, DocumentSpreadsheet = 92, DocumentPresentation = 93, DocumentText = 94, DocumentWeb = 95, DocumentEmail = 96, Notification = 101, Static = 116, PushButtonMenu = 129, Switch = 130,
}

internal enum State { Active = 1, Checked = 4, Editable = 7, Enabled = 8, Expandable = 9, Expanded = 10, Focusable = 11, Focused = 12, Modal = 16, MultiLine = 17, Pressed = 20, Selectable = 22, Selected = 23, Sensitive = 24, Showing = 25, Visible = 30, Checkable = 41, ReadOnly = 43 }

/// <summary>A part of a window as it was read, with the parts in it.</summary>
internal sealed class Seen(Node at, Seen? parent)
{
    public Node At { get; } = at;
    public Seen? Parent { get; } = parent;
    public Kind Kind { get; set; }
    public ulong States { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>What stands in it, for a field or a text without a name.</summary>
    public string? Words { get; set; }
    /// <summary>In the window, not on the screen.</summary>
    public Box Box { get; set; }
    public IReadOnlyList<string> Faces { get; set; } = [];
    public List<Seen> Kids { get; } = [];
    public bool IsLost { get; set; }

    public bool Is(State state) => (States >> (int)state & 1) != 0;
    public bool Has(string face) => Faces.Contains("org.a11y.atspi." + face);
    public bool IsPage => Kind == Kind.DocumentWeb;

    public IEnumerable<Seen> Below() => Kids.SelectMany(k => k.Below().Prepend(k));
    public IEnumerable<Seen> Above() { for (var one = Parent; one is not null; one = one.Parent) yield return one; }
}
