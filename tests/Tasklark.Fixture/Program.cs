using System.Drawing;
using System.Windows.Forms;

// A window with one of everything, for the live tests. What was done to it shows in the status line.
Application.EnableVisualStyles();
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

var form = new Form { Text = "Tasklark Fixture", ClientSize = new Size(760, 640), StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Font = new Font("Segoe UI", 10) };
var status = new Label { Text = "Status: ready", AutoSize = true, Location = new Point(20, 600), Name = "status" };
form.Controls.Add(status);
void Did(string what) => status.Text = "Status: " + what;

void Button(string text, int x, int y, string did)
{
    var button = new Button { Text = text, Location = new Point(x, y), Size = new Size(110, 34) };
    button.Click += (_, _) => Did(did);
    form.Controls.Add(button);
}

TextBox Field(string label, int y, bool secret = false)
{
    form.Controls.Add(new Label { Text = label, Location = new Point(20, y + 4), Size = new Size(90, 24) });
    var field = new TextBox { AccessibleName = label, Location = new Point(120, y), Width = 240, UseSystemPasswordChar = secret };
    form.Controls.Add(field);
    return field;
}

Button("Save", 20, 16, "saved");
Button("Delete", 140, 16, "deleted");
Button("Archive", 260, 16, "archived");
Field("Name", 70);
Field("City", 106);
Field("Password", 142, secret: true).Text = "hunter2";

var dark = new CheckBox { Text = "Dark mode", Location = new Point(120, 180), AutoSize = true };
dark.CheckedChanged += (_, _) => Did(dark.Checked ? "dark" : "light");
form.Controls.Add(dark);

var row = 0;
foreach (var thing in new[] { "Blue mug", "Green teapot", "Red bowl" })
{
    form.Controls.Add(new Label { Text = thing, Location = new Point(20, 226 + row * 40), Size = new Size(120, 24) });
    Button("Edit", 160, 220 + row * 40, "edit " + thing.ToLowerInvariant());
    row++;
}

var notes = new TextBox { AccessibleName = "Notes", Multiline = true, Location = new Point(20, 350), Size = new Size(340, 120) };
form.Controls.Add(notes);

var list = new ListBox { AccessibleName = "Cities", Location = new Point(400, 20), Size = new Size(320, 340), IntegralHeight = false };
for (var i = 1; i <= 200; i++) list.Items.Add($"Place {i}");
list.SelectedIndexChanged += (_, _) => Did("chose " + list.SelectedItem);
form.Controls.Add(list);

// Painted, so that Windows knows of no button here; only the picture shows it.
var game = new Painted { Location = new Point(400, 390), Size = new Size(320, 90) };
game.MouseClick += (_, e) => Did(e.X is > 60 and < 260 && e.Y is > 15 and < 75 ? "game started" : "missed the button");
form.Controls.Add(game);

Application.Run(form);

internal sealed class Painted : Control
{
    protected override AccessibleObject CreateAccessibilityInstance() => new Silent(this);

    private sealed class Silent(Control owner) : ControlAccessibleObject(owner)
    {
        public override string? Name => null;
        public override AccessibleRole Role => AccessibleRole.Graphic;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.FromArgb(24, 60, 90));
        e.Graphics.FillRectangle(Brushes.Gold, 60, 15, 200, 60);
        using var font = new Font("Segoe UI", 16, FontStyle.Bold);
        e.Graphics.DrawString("Start game", font, Brushes.Black, new RectangleF(60, 15, 200, 60), new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
    }
}
