namespace Tasklark;

/// <summary>
/// The rows of a list that have no name of their own, in chat apps above all: the name is only a text inside the row.
/// A person calls the row by that text.
/// </summary>
public static class Rows
{
    /// <summary>
    /// The rows that get a name, in their order. Where a row and a thing to press in it are the same, only that thing counts.
    /// An icon may have its name in a text that is shown nowhere; <paramref name="hidden"/> tells what texts belong to it.
    /// </summary>
    public static IEnumerable<(int At, Element Row)> Named(IReadOnlyList<(int At, Element Row, bool IsPressed)> nameless, IReadOnlyList<Element> texts, IReadOnlyList<Element> named,
        Func<Element, IReadOnlyList<string>>? hidden = null)
    {
        var given = new List<(int At, Element Row)>();
        var rows = nameless.Where(n => n.Row.Bounds is { Height: > 8 and <= 90, Width: > 20 }).ToList();
        foreach (var (at, row, isPressed) in rows)
        {
            if (rows.Any(r => r.IsPressed && r.Row != row && Holds(row.Bounds, r.Row.Bounds) && (!isPressed || !Holds(r.Row.Bounds, row.Bounds)))) continue;
            var inside = texts.Where(t => Holds(row.Bounds, t.Bounds)).Select(t => t.Label).Distinct().Take(4).ToList();
            if (inside.Count == 0 && isPressed && hidden is not null) inside = [.. hidden(row).Where(t => t.Length > 0).Distinct().Take(4)];
            if (inside.Count is 0 or 4 || inside.Sum(t => t.Length) > 80) continue;
            var name = string.Join(", ", inside);
            // It has its name after all, on the row around it.
            if (named.Any(n => n.Label == name && !n.IsText && (Holds(n.Bounds, row.Bounds) || Holds(row.Bounds, n.Bounds)))) continue;
            // Of two in the same place, the inner one takes the click; it comes later.
            given.RemoveAll(g => g.Row.Label == name && Holds(g.Row.Bounds, row.Bounds) && Holds(row.Bounds, g.Row.Bounds));
            given.Add((at, row with { Label = name, Role = isPressed && row.Role == "button" ? "link" : row.Role }));
        }
        return given;
    }

    /// <summary>Whether a wide row has no text yet. A button with only a picture on it has none anywhere.</summary>
    public static bool LackText(IReadOnlyList<(int At, Element Row, bool IsPressed)> nameless, IReadOnlyList<Element> texts) =>
        nameless.Any(n => n.Row.Bounds is { Height: > 8 and <= 90, Width: > 120 } && !texts.Any(t => Holds(n.Row.Bounds, t.Bounds)));

    private static bool Holds(Box outer, Box inner) => outer.Contains(inner.CenterX, inner.CenterY) && inner.Width <= outer.Width && inner.Height <= outer.Height;
}
