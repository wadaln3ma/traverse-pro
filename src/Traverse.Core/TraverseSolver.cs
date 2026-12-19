namespace Traverse.Core;

public enum TraverseKind { Loop, Link }
public enum AdjustmentMethod { Compass, Transit, LeastSquares }

/// <summary>One occupied station: the angle right turned there and the distance to the next station.</summary>
public sealed record Station(string Name, double? Angle, double? Distance);

/// <summary>
/// Loop: starts and ends on station 0; the backsight azimuth is from station 0 to the last station.
/// Link: runs from a known start to a known end point; the backsight azimuth is from the start to its backsight,
/// and the end azimuth (optional) is from the end to its foresight.
/// </summary>
public sealed record TraverseInput(
    TraverseKind Kind, Pt Start, double BacksightAzimuth, IReadOnlyList<Station> Stations,
    Pt? End = null, double? EndAzimuth = null, double Scale = 1.0);

public sealed record Leg(string From, string To, double Azimuth, double Distance, double DE, double DN, double CE, double CN);
public sealed record AdjustedStation(string Name, double E, double N, double SigmaE = 0, double SigmaN = 0, double EllipseA = 0, double EllipseB = 0, double EllipseAzimuth = 0);

public sealed record TraverseResult(
    double? AngularMisclosure, double AngleCorrection, int AngleCount,
    double MisE, double MisN, double LinearMisclosure, double Length, double Precision,
    IReadOnlyList<AdjustedStation> Points, IReadOnlyList<Leg> Legs,
    double? Sigma0 = null, int? Redundancy = null);

public sealed class TraverseException(string message) : Exception(message);

public static class TraverseSolver
{
    /// <summary>Compass (Bowditch) or transit adjustment, or least squares on top of compass for approximate coordinates.</summary>
    public static TraverseResult Solve(TraverseInput t, AdjustmentMethod method, double sdAngle = 5 * Angles.Second, Func<double, double>? sdDistance = null)
    {
        var r = Classic(t, method == AdjustmentMethod.Transit ? AdjustmentMethod.Transit : AdjustmentMethod.Compass);
        if (method != AdjustmentMethod.LeastSquares) return r;

        var (pts, obs) = LeastSquares.TraverseNetwork(t, r.Points.Select(p => new Pt(p.E, p.N)).ToList(), sdAngle, sdDistance ?? (d => 0.002 + 2e-6 * d));
        var ls = LeastSquares.Adjust(pts, obs);
        var n = t.Stations.Count;
        var adjusted = ls.Points.Take(n).Select((p, i) => new AdjustedStation(t.Stations[i].Name, p.E, p.N, p.SigmaE, p.SigmaN, p.EllipseA, p.EllipseB, p.EllipseAzimuth)).ToList();
        return r with { Points = adjusted, Sigma0 = ls.Sigma0, Redundancy = ls.Redundancy };
    }

    public static TraverseResult Classic(TraverseInput t, AdjustmentMethod method)
    {
        var st = t.Stations;
        var loop = t.Kind == TraverseKind.Loop;
        var nLegs = loop ? st.Count : st.Count - 1;
        if (nLegs < (loop ? 3 : 1)) throw new TraverseException(loop ? "A loop needs at least 3 stations" : "A link needs at least 2 stations");
        var target = loop ? t.Start : t.End ?? throw new TraverseException("A link traverse needs the end point");

        double Angle(int i) => st[i].Angle is { } a && double.IsFinite(a) ? a : throw new TraverseException($"Station {Label(i)} has no angle");
        double Dist(int i) => st[i].Distance is { } d && double.IsFinite(d)
            ? (d > 0 ? d * t.Scale : throw new TraverseException($"Distance from {Label(i)} must be positive"))
            : throw new TraverseException($"Station {Label(i)} has no distance");
        string Label(int i) => string.IsNullOrWhiteSpace(st[i].Name) ? (i + 1).ToString() : st[i].Name;

        // 1. Carry azimuths round and find the angular misclosure.
        var az = new double[nLegs];
        var back = t.BacksightAzimuth;
        for (var i = 0; i < nLegs; i++) { var f = back + Angle(i); az[i] = Angles.Norm(f); back = f + Math.PI; }

        double? angular = null;
        var count = 0;
        if (loop) { angular = Angles.Wrap(back - t.BacksightAzimuth); count = nLegs; }
        else if (t.EndAzimuth is { } endAz && st[^1].Angle is not null) { angular = Angles.Wrap(back + Angle(st.Count - 1) - endAz); count = nLegs + 1; }
        var c = angular is { } w ? -w / count : 0;
        for (var i = 0; i < nLegs; i++) az[i] = Angles.Norm(az[i] + c * (i + 1));

        // 2. Latitudes and departures, and the linear misclosure.
        var d = Enumerable.Range(0, nLegs).Select(Dist).ToArray();
        var dE = az.Select((a, i) => d[i] * Math.Sin(a)).ToArray();
        var dN = az.Select((a, i) => d[i] * Math.Cos(a)).ToArray();
        var misE = t.Start.E + dE.Sum() - target.E;
        var misN = t.Start.N + dN.Sum() - target.N;
        var length = d.Sum();
        var linear = Math.Sqrt(misE * misE + misN * misN);

        // 3. Share it out: Bowditch in proportion to leg length, transit to |ΔE| and |ΔN|.
        double sE = dE.Sum(x => Math.Abs(x)), sN = dN.Sum(x => Math.Abs(x));
        var cE = dE.Select((x, i) => method == AdjustmentMethod.Transit ? (sE > 0 ? -misE * Math.Abs(x) / sE : 0) : -misE * d[i] / length).ToArray();
        var cN = dN.Select((x, i) => method == AdjustmentMethod.Transit ? (sN > 0 ? -misN * Math.Abs(x) / sN : 0) : -misN * d[i] / length).ToArray();

        var pts = new List<AdjustedStation> { new(st[0].Name, t.Start.E, t.Start.N) };
        for (var i = 0; i < nLegs; i++)
            pts.Add(new AdjustedStation(st[(i + 1) % st.Count].Name, pts[i].E + dE[i] + cE[i], pts[i].N + dN[i] + cN[i]));
        pts[nLegs] = pts[nLegs] with { E = target.E, N = target.N };   // remove floating-point dust at the closing point

        var legs = Enumerable.Range(0, nLegs).Select(i => new Leg(st[i].Name, st[(i + 1) % st.Count].Name, az[i], d[i], dE[i], dN[i], cE[i], cN[i])).ToList();
        if (loop) pts.RemoveAt(pts.Count - 1);   // the loop's last point is the first one again
        return new TraverseResult(angular, c, count, misE, misN, linear, length, linear > 0 ? length / linear : double.PositiveInfinity, pts, legs);
    }

    /// <summary>UTM point scale factor at an easting (well under 1 ppm inside a zone).</summary>
    public static double UtmScale(double easting, double k0 = 0.9996, double falseEasting = 500000)
    {
        const double R = 6381000;
        var x = (easting - falseEasting) / k0;
        return k0 * (1 + x * x / (2 * R * R) + Math.Pow(x, 4) / (24 * Math.Pow(R, 4)));
    }

    /// <summary>Ground-to-grid factor: UTM scale × elevation factor.</summary>
    public static double CombinedScale(double easting, double height) => UtmScale(easting) * 6381000 / (6381000 + height);
}
