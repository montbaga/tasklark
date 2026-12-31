using System.Globalization;
using SkiaSharp;

namespace Tasklark.Body;

/// <summary>What a window shows, as a picture.</summary>
public static class Picture
{
    /// <summary>A window's looks in a few colours. A blinking cursor is too small to count.</summary>
    public static int[] LooksOf(nint window)
    {
        if (GnomeShell.Here.Shot(window) is not { } shot || SKBitmap.Decode(shot) is not { } picture) return [];
        using (picture)
        {
            using var small = picture.Resize(new SKImageInfo(48, 32), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (small is null) return [];
            return [.. small.Pixels.Select(c => (c.Red >> 4) << 8 | (c.Green >> 4) << 4 | c.Blue >> 4)];
        }
    }

    /// <summary>Some apps never stand quite still: a small picture that moves is no reason to wait.</summary>
    public static bool IsAlike(int[]? now, int[]? before) => now is not null && before is not null && now.Length == before.Length && now.Zip(before).Count(p => p.First != p.Second) <= now.Length / 100;

    /// <summary>As a JPEG no wider than `maxWidth`, with the marks written on it.</summary>
    public static byte[]? Of(nint window, Box box, int maxWidth, IReadOnlyList<Mark>? marks) => GnomeShell.Here.Shot(window) is { } shot ? Draw(shot, box, maxWidth, marks) : null;

    internal static byte[]? Draw(byte[] shot, Box box, int maxWidth, IReadOnlyList<Mark>? marks)
    {
        using var picture = SKBitmap.Decode(shot);
        if (picture is null) return null;
        // On a screen with small dots there is more than one of them to a place.
        var dense = picture.Width / (float)Math.Max(1, box.Width);
        var scale = Math.Min(1f, maxWidth / (float)picture.Width);
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);
        canvas.Scale(scale);
        using (var image = SKImage.FromBitmap(picture)) canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (marks is { Count: > 0 })
        {
            using var font = new SKFont(SKTypeface.FromFamilyName("Ubuntu", SKFontStyle.Bold) ?? SKTypeface.Default, Math.Max(9, picture.Width / 160f));
            using var pen = new SKPaint { Color = new SKColor(214, 40, 90, 200), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            using var ground = new SKPaint { Color = SKColors.Black };
            using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
            foreach (var mark in marks)
            {
                var place = SKRect.Create((mark.Bounds.X - box.X) * dense, (mark.Bounds.Y - box.Y) * dense, mark.Bounds.Width * dense, mark.Bounds.Height * dense);
                canvas.DrawRect(place, pen);
                canvas.DrawRect(place.Left, place.Top, font.MeasureText(mark.Name) + 2, font.Size * 1.2f, ground);
                canvas.DrawText(mark.Name, place.Left + 1, place.Top + font.Size, font, ink);
            }
        }
        using var done = surface.Snapshot();
        using var data = done.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    /// <summary>The lines of text on it and where they are, read by Tesseract on this PC. Nothing when that isn't there.</summary>
    internal static IReadOnlyList<TextLine> Lines(byte[] shot, Box box)
    {
        if (!Run.Has("tesseract")) return [];
        using var picture = SKBitmap.Decode(shot);
        if (picture is null) return [];
        // Letters on a screen are small for it; twice the size it reads them well.
        var grown = picture.Width > 2600 ? 1f : 2f;
        using var big = picture.Resize(new SKImageInfo((int)(picture.Width * grown), (int)(picture.Height * grown)), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var image = SKImage.FromBitmap(big);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var file = Path.Combine(Path.GetDirectoryName(Win.Native.Door)!, $"read-{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(file, png.ToArray());
            var said = Run.Read("tesseract", [file, "stdout", "--psm", "11", "tsv"], 15_000)?.Text;
            return said is null ? [] : Parse(said, grown * picture.Width / Math.Max(1, box.Width), box);
        }
        catch (IOException) { return []; }
        finally { File.Delete(file); }
    }

    internal static List<TextLine> Parse(string tsv, float scale, Box box)
    {
        var lines = new List<TextLine>();
        var (at, group) = ("", new List<(string Text, Box Box)>());
        foreach (var cells in tsv.Split('\n').Skip(1).Select(l => l.TrimEnd('\r').Split('\t')))
        {
            if (cells.Length < 12 || cells[0] != "5" || !float.TryParse(cells[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var sure) || sure < 30 || cells[11].Trim().Length == 0) continue;
            int Of(int i) => (int)(int.Parse(cells[i], CultureInfo.InvariantCulture) / scale);
            var word = (Text: cells[11].Trim(), Box: new Box(box.X + Of(6), box.Y + Of(7), Of(8), Of(9)));
            var line = string.Join('.', cells[2..5]);
            // Two buttons side by side come as one line: a wide gap parts them.
            if (line != at || group.Count > 0 && word.Box.X - group[^1].Box.Right > word.Box.Height * 1.2) Flush();
            at = line;
            group.Add(word);
        }
        Flush();
        return lines;

        void Flush()
        {
            if (group.Count == 0) return;
            int left = group.Min(w => w.Box.X), top = group.Min(w => w.Box.Y);
            lines.Add(new TextLine(string.Join(' ', group.Select(w => w.Text)), new Box(left, top, group.Max(w => w.Box.Right) - left, group.Max(w => w.Box.Bottom) - top)));
            group.Clear();
        }
    }
}
