using System.Globalization;
using System.Text.RegularExpressions;

namespace Traverse.Core;

public enum AngleUnit { Dms, Degrees, Gon }

/// <summary>Angle parsing and formatting. Everything inside the engine is in radians.</summary>
public static partial class Angles
{
    public const double Tau = 2 * Math.PI;
    public const double Rho = 180 / Math.PI;               // degrees per radian
    public const double Second = Math.PI / 648000;        // one arc-second in radians
    public const double Cc = Math.PI / 2000000;           // one centesimal second in radians
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Wrap to [0, 2π).</summary>
    public static double Norm(double a) => ((a % Tau) + Tau) % Tau;

    /// <summary>Wrap to (−π, π].</summary>
    public static double Wrap(double a)
    {
        var x = Norm(a);
        return x > Math.PI ? x - Tau : x;
    }

    /// <summary>
    /// Parse an angle as a surveyor types it.
    /// Dms: "123°45'30.5\"", "123 45 30.5", "123-45-30", "123:45:30", or "123.45305" (DDD.MMSS).
    /// Degrees: decimal degrees. Gon: 400 to a circle.
    /// </summary>
    public static double Parse(string text, AngleUnit unit)
    {
        var s = (text ?? "").Trim().Replace(',', '.');
        if (s.Length == 0) throw new FormatException("Empty angle");
        var neg = s.StartsWith('-');
        var body = neg ? s[1..] : s;
        double deg;
        if (unit == AngleUnit.Gon) deg = Num(body) * 0.9;
        else if (unit == AngleUnit.Degrees) deg = Num(body);
        else
        {
            var parts = Separators().Split(body).Where(p => p.Length > 0).ToArray();
            if (parts.Length == 1)
            {
                // DDD.MMSS: read the digits as text so 0.1 never becomes 0.0999…
                var dot = parts[0].Split('.');
                var f = (dot.Length > 1 ? dot[1] : "").PadRight(4, '0');
                var m = double.Parse(f[..2], Inv);
                var sec = double.Parse(f.Substring(2, 2) + "." + (f.Length > 4 ? f[4..] : "0"), Inv);
                deg = Check(Num(dot[0]), m, sec);
            }
            else if (parts.Length <= 3)
            {
                deg = Check(Num(parts[0]), Num(parts[1]), parts.Length > 2 ? Num(parts[2]) : 0);
            }
            else throw new FormatException($"Can't read “{text}” as an angle");
        }
        return (neg ? -deg : deg) / Rho;
    }

    public static bool TryParse(string text, AngleUnit unit, out double radians, out string? error)
    {
        try { radians = Parse(text, unit); error = null; return true; }
        catch (FormatException ex) { radians = double.NaN; error = ex.Message; return false; }
    }

    private static double Num(string s)
    {
        if (!NumberPattern().IsMatch(s)) throw new FormatException($"“{s}” is not a number");
        return double.Parse(s, Inv);
    }

    private static double Check(double d, double m, double s)
    {
        if (m >= 60) throw new FormatException($"Minutes must be under 60 (got {m})");
        if (s >= 60) throw new FormatException($"Seconds must be under 60 (got {s})");
        return d + m / 60 + s / 3600;
    }

    /// <summary>Format radians. dp is decimals on the seconds (Dms) or extra decimals (Degrees, Gon).</summary>
    public static string Format(double rad, AngleUnit unit, int dp = 1, bool signed = false)
    {
        var sign = rad < 0 ? "−" : signed ? "+" : "";
        var a = Math.Abs(rad);
        if (unit == AngleUnit.Gon) return sign + (a * 200 / Math.PI).ToString("F" + (dp + 3), Inv) + " gon";
        if (unit == AngleUnit.Degrees) return sign + (a * Rho).ToString("F" + (dp + 4), Inv) + "°";
        var k = Math.Pow(10, dp);
        var t = (long)Math.Round(a * Rho * 3600 * k);       // whole units of 10^-dp seconds
        var d = t / (long)(3600 * k); t -= d * (long)(3600 * k);
        var m = t / (long)(60 * k); t -= m * (long)(60 * k);
        var s = (t / k).ToString("F" + dp, Inv).PadLeft(dp > 0 ? dp + 3 : 2, '0');
        return $"{sign}{d}°{m:00}′{s}″";
    }

    /// <summary>Small angles (misclosures, corrections) in seconds, or cc for gon.</summary>
    public static string FormatSmall(double rad, AngleUnit unit, int dp = 1)
    {
        var v = unit == AngleUnit.Gon ? rad / Cc : rad / Second;
        return (v < 0 ? "−" : "+") + Math.Abs(v).ToString("F" + dp, Inv) + (unit == AngleUnit.Gon ? " cc" : "″");
    }

    public static double SmallToRadians(double value, AngleUnit unit) => value * (unit == AngleUnit.Gon ? Cc : Second);

    [GeneratedRegex(@"[°'′""″:\s-]+")] private static partial Regex Separators();
    [GeneratedRegex(@"^(\d+(\.\d*)?|\.\d+)$")] private static partial Regex NumberPattern();
}
