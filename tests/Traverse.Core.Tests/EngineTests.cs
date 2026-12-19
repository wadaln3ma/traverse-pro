using Traverse.Core;

namespace Traverse.Core.Tests;

// The same checks as the web app's engine tests, so the C# port is held to the same standard.
public class AngleTests
{
    private static double Deg(double d) => d / Angles.Rho;

    [Theory]
    [InlineData("123°45'30.5\"")]
    [InlineData("123 45 30.5")]
    [InlineData("123-45-30.5")]
    [InlineData("123:45:30.5")]
    [InlineData("123.45305")]
    [InlineData("123°45′30.5″")]
    public void Reads_every_way_a_surveyor_types_an_angle(string s) =>
        Assert.Equal(Deg(123 + 45 / 60.0 + 30.5 / 3600), Angles.Parse(s, AngleUnit.Dms), 12);

    [Fact]
    public void Reads_other_units_and_signs()
    {
        Assert.Equal(Deg(90 + 10 / 60.0), Angles.Parse("90.1", AngleUnit.Dms), 12);   // 90.1 = 90°10′
        Assert.Equal(Deg(90), Angles.Parse("100", AngleUnit.Gon), 12);
        Assert.Equal(-30 * Angles.Second, Angles.Parse("-0.0030", AngleUnit.Dms), 12);
    }

    [Theory]
    [InlineData("10.6000")]
    [InlineData("10 30 61")]
    [InlineData("abc")]
    public void Rejects_impossible_angles(string s) => Assert.Throws<FormatException>(() => Angles.Parse(s, AngleUnit.Dms));

    [Fact]
    public void Formats_without_roll_over_errors()
    {
        Assert.Equal("360°00′00.0″", Angles.Format(Deg(359.99999999), AngleUnit.Dms, 1));
        Assert.Equal("11°00′00.0″", Angles.Format(Deg(10 + 59 / 60.0 + 59.96 / 3600), AngleUnit.Dms, 1));
        Assert.Equal("45°00′05″", Angles.Format(Angles.Parse("45 00 05", AngleUnit.Dms), AngleUnit.Dms, 0));
        Assert.Equal("100.0000 gon", Angles.Format(Deg(90), AngleUnit.Gon, 1));
    }
}

public class TraverseTests
{
    private static readonly Pt[] T = [new(1000, 1000), new(1128, 1096), new(1296, 1042), new(1262, 884), new(1088, 862)];

    internal static TraverseInput Loop(IReadOnlyList<Pt> p)
    {
        var n = p.Count;
        return new TraverseInput(TraverseKind.Loop, p[0], Cogo.Azimuth(p[0], p[n - 1]),
            p.Select((x, i) => new Station($"S{i + 1}", Cogo.AngleRight(p[(i + n - 1) % n], x, p[(i + 1) % n]), Cogo.Distance(x, p[(i + 1) % n]))).ToList());
    }

    [Theory]
    [InlineData(AdjustmentMethod.Compass)]
    [InlineData(AdjustmentMethod.Transit)]
    [InlineData(AdjustmentMethod.LeastSquares)]
    public void Perfect_observations_give_back_the_true_points(AdjustmentMethod m)
    {
        var r = TraverseSolver.Solve(Loop(T), m);
        Assert.Equal(0, r.AngularMisclosure!.Value, 12);
        Assert.Equal(0, r.LinearMisclosure, 9);
        for (var i = 0; i < T.Length; i++) { Assert.Equal(T[i].E, r.Points[i].E, 6); Assert.Equal(T[i].N, r.Points[i].N, 6); }
    }

    [Fact]
    public void Works_whichever_way_round_the_loop_is_walked()
    {
        var r = TraverseSolver.Classic(Loop(T.AsEnumerable().Reverse().ToArray()), AdjustmentMethod.Compass);
        Assert.Equal(0, r.LinearMisclosure, 9);
    }

    [Fact]
    public void Matches_an_independent_calculation_of_a_square_with_errors()
    {
        var t = Loop([new(0, 0), new(0, 100), new(100, 100), new(100, 0)]);
        var st = t.Stations.ToList();
        st[1] = st[1] with { Angle = st[1].Angle + 10 * Angles.Second };
        st[2] = st[2] with { Distance = st[2].Distance + 0.02 };
        var r = TraverseSolver.Classic(t with { Stations = st }, AdjustmentMethod.Compass);
        Assert.Equal(10, r.AngularMisclosure!.Value / Angles.Second, 6);
        Assert.Equal(-2.5, r.AngleCorrection / Angles.Second, 6);
        Assert.Equal(-0.0024243402, r.MisE, 9);   // the web app's test value, checked in Python
        Assert.Equal(-0.0224240684, r.MisN, 9);
    }

    [Fact]
    public void Noisy_loops_always_close_and_Bowditch_is_proportional()
    {
        var rng = new Random(7);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        for (var k = 0; k < 200; k++)
        {
            var t = Loop(T);
            t = t with { Stations = t.Stations.Select(s => s with { Angle = s.Angle + Gauss() * 8 * Angles.Second, Distance = s.Distance + Gauss() * 0.004 }).ToList() };
            var r = TraverseSolver.Classic(t, AdjustmentMethod.Compass);
            var closeE = r.Points[^1].E + r.Legs[^1].DE + r.Legs[^1].CE;
            var closeN = r.Points[^1].N + r.Legs[^1].DN + r.Legs[^1].CN;
            Assert.Equal(T[0].E, closeE, 8);
            Assert.Equal(T[0].N, closeN, 8);
            foreach (var l in r.Legs) Assert.Equal(r.LinearMisclosure / r.Length, Math.Sqrt(l.CE * l.CE + l.CN * l.CN) / l.Distance, 12);
        }
    }

    internal static TraverseInput Link()
    {
        Pt[] P = [new(500, 500), new(620, 610), new(780, 640), new(910, 560)];
        Pt bs = new(400, 520), fs = new(1000, 700);
        return new TraverseInput(TraverseKind.Link, P[0], Cogo.Azimuth(P[0], bs),
            P.Select((p, i) => new Station($"P{i}", Cogo.AngleRight(i > 0 ? P[i - 1] : bs, p, i < 3 ? P[i + 1] : fs), i < 3 ? Cogo.Distance(p, P[i + 1]) : null)).ToList(),
            P[3], Cogo.Azimuth(P[3], fs));
    }

    [Fact]
    public void Link_traverse_holds_both_ends_and_checks_the_angles()
    {
        var t = Link();
        var st = t.Stations.ToList();
        st[1] = st[1] with { Angle = st[1].Angle + 12 * Angles.Second };
        var r = TraverseSolver.Classic(t with { Stations = st }, AdjustmentMethod.Compass);
        Assert.Equal(12, r.AngularMisclosure!.Value / Angles.Second, 6);
        Assert.Equal(4, r.AngleCount);
        Assert.Equal(910, r.Points[3].E, 9);
        Assert.Equal(560, r.Points[3].N, 9);
    }

    [Fact]
    public void Reports_a_missing_distance_by_station_name()
    {
        var t = Loop(T);
        var st = t.Stations.ToList();
        st[2] = st[2] with { Distance = null };
        var ex = Assert.Throws<TraverseException>(() => TraverseSolver.Classic(t with { Stations = st }, AdjustmentMethod.Compass));
        Assert.Contains("S3 has no distance", ex.Message);
    }

    [Fact]
    public void Utm_scale_is_0_9996_on_the_central_meridian()
    {
        Assert.Equal(0.9996, TraverseSolver.UtmScale(500000), 12);
        Assert.True(Math.Abs(TraverseSolver.UtmScale(680000) - 1) < 2e-5);
    }
}

public class LeastSquaresTests
{
    private static readonly Pt[] T = [new(1000, 1000), new(1128, 1096), new(1296, 1042), new(1262, 884), new(1088, 862)];

    [Fact]
    public void Loop_has_three_degrees_of_freedom_and_recovers_the_truth()
    {
        var t = TraverseTests.Loop(T);
        var approx = T.Select((p, i) => i == 0 ? p : new Pt(p.E + 0.3, p.N - 0.2)).ToList();
        var (pts, obs) = LeastSquares.TraverseNetwork(t, approx, 5 * Angles.Second, d => 0.002 + 2e-6 * d);
        var r = LeastSquares.Adjust(pts, obs);
        Assert.Equal(3, r.Redundancy);
        for (var i = 0; i < T.Length; i++) { Assert.Equal(T[i].E, r.Points[i].E, 6); Assert.Equal(T[i].N, r.Points[i].N, 6); }
    }

    [Fact]
    public void Variance_factor_averages_one_when_the_noise_matches_the_stated_precision()
    {
        var rng = new Random(11);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        var s0 = new List<double>();
        for (var k = 0; k < 400; k++)
        {
            var t = TraverseTests.Loop(T);
            t = t with { Stations = t.Stations.Select(s => s with { Angle = s.Angle + Gauss() * 5 * Angles.Second, Distance = s.Distance + Gauss() * (0.002 + 2e-6 * s.Distance!.Value) }).ToList() };
            var r = TraverseSolver.Solve(t, AdjustmentMethod.LeastSquares, 5 * Angles.Second, d => 0.002 + 2e-6 * d);
            s0.Add(r.Sigma0!.Value * r.Sigma0!.Value);
        }
        Assert.InRange(s0.Average(), 0.85, 1.15);
    }

    [Fact]
    public void Link_adjustment_has_three_degrees_of_freedom_and_holds_the_ends()
    {
        var t = TraverseTests.Link();
        var r = TraverseSolver.Solve(t, AdjustmentMethod.LeastSquares, 5 * Angles.Second, _ => 0.003);
        Assert.Equal(3, r.Redundancy);
        Assert.Equal(500, r.Points[0].E, 9);
        Assert.Equal(560, r.Points[3].N, 9);
    }

    [Fact]
    public void Error_ellipses_are_zero_at_the_fixed_point_and_ordered()
    {
        var r = TraverseSolver.Solve(TraverseTests.Loop(T), AdjustmentMethod.LeastSquares);
        Assert.Equal(0, r.Points[0].EllipseA);
        foreach (var p in r.Points.Skip(1)) Assert.True(p.EllipseA >= p.EllipseB && p.EllipseA > 0);
    }
}

public class FieldBookTests
{
    [Fact]
    public void Reads_commas_tabs_and_spaces()
    {
        var rows = FieldBook.ParseRows("# station, angle, distance\nCP1, 248 21 06, 160.480\nCP2\t234.5323\t176.739\nCP3 264 08 52 161.362\n\nB,173 31 59,");
        Assert.Equal(4, rows.Count);
        Assert.Equal(("CP1", "248 21 06", "160.480"), rows[0]);
        Assert.Equal(("CP2", "234.5323", "176.739"), rows[1]);
        Assert.Equal(("CP3", "264 08 52", "161.362"), rows[2]);
        Assert.Equal(("B", "173 31 59", ""), rows[3]);
    }
}
