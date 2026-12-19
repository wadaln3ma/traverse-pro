namespace Traverse.Core;

/// <summary>A grid point: easting and northing in metres.</summary>
public readonly record struct Pt(double E, double N);

/// <summary>Plane coordinate geometry. Azimuths are clockwise from grid north, in radians.</summary>
public static class Cogo
{
    public static double Azimuth(Pt a, Pt b) => Angles.Norm(Math.Atan2(b.E - a.E, b.N - a.N));
    public static double Distance(Pt a, Pt b) => Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));
    public static Pt Forward(Pt p, double azimuth, double distance) => new(p.E + distance * Math.Sin(azimuth), p.N + distance * Math.Cos(azimuth));

    /// <summary>Angle right at <paramref name="at"/>, clockwise from the backsight to the foresight.</summary>
    public static double AngleRight(Pt from, Pt at, Pt to) => Angles.Norm(Azimuth(at, to) - Azimuth(at, from));

    /// <summary>Area (m²) and perimeter (m) of a polygon given in order.</summary>
    public static (double Area, double Perimeter) Polygon(IReadOnlyList<Pt> pts)
    {
        double twice = 0, perimeter = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            Pt a = pts[i], b = pts[(i + 1) % pts.Count];
            twice += a.E * b.N - b.E * a.N;
            perimeter += Distance(a, b);
        }
        return (Math.Abs(twice) / 2, perimeter);
    }
}
