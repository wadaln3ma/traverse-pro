using System.Globalization;

namespace Traverse.Core;

/// <summary>Reads stations pasted from a field book or spreadsheet: name, angle, distance per line.</summary>
public static class FieldBook
{
    public static List<(string Name, string Angle, string Distance)> ParseRows(string text) =>
        (text ?? "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(Split)
            .Where(c => c.Length >= 2)
            .Select(c => (c[0].Trim(), c[1].Trim(), c.Length > 2 ? c[2].Trim() : ""))
            .ToList();

    private static readonly char[] Delimiters = { ',', ';', '\t' };

    /// <summary>Commas, semicolons or tabs split columns. With spaces only, "CP1 248 21 06 160.480"
    /// keeps the angle's three parts together: first word is the name, last is the distance.</summary>
    private static string[] Split(string line)
    {
        if (line.IndexOfAny(Delimiters) >= 0) return line.Split(Delimiters);
        var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return w.Length <= 3 ? w : new[] { w[0], string.Join(' ', w[1..^1]), w[^1] };
    }

    public static bool TryNumber(string s, out double v) =>
        double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
}
