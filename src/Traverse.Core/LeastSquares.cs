namespace Traverse.Core;

public sealed record NetPoint(string Id, double E, double N, bool Fixed);

public abstract record Observation(double Value, double Sd);
public sealed record AngleObs(string At, string From, string To, double Value, double Sd) : Observation(Value, Sd);
public sealed record DistanceObs(string From, string To, double Value, double Sd) : Observation(Value, Sd);
public sealed record AzimuthObs(string From, string To, double Value, double Sd, bool Datum = false) : Observation(Value, Sd);

public sealed record AdjustedNetPoint(string Id, double E, double N, double SigmaE, double SigmaN, double EllipseA, double EllipseB, double EllipseAzimuth);
public sealed record NetworkResult(IReadOnlyList<AdjustedNetPoint> Points, IReadOnlyList<(Observation Obs, double Residual, double Standardised)> Residuals, double Sigma0, int Redundancy, int Iterations);

/// <summary>Least-squares adjustment of a 2D network of angles, distances and azimuths (Gauss–Markov, Gauss–Newton).</summary>
public static class LeastSquares
{
    public static NetworkResult Adjust(IReadOnlyList<NetPoint> points, IReadOnlyList<Observation> obs, int maxIterations = 20)
    {
        var P = points.ToDictionary(p => p.Id, p => (p.E, p.N));
        var free = points.Where(p => !p.Fixed).Select(p => p.Id).ToList();
        var col = free.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => 2 * x.i);
        int u = 2 * free.Count, dof = obs.Count - u;
        if (dof < 0) throw new TraverseException("Not enough observations to fix every point");
        foreach (var o in obs) foreach (var id in Ids(o)) if (!P.ContainsKey(id)) throw new TraverseException($"Unknown point “{id}”");

        var N = new double[u, u];
        var it = 0;
        for (; it < maxIterations; it++)
        {
            N = new double[u, u];
            var b = new double[u];
            foreach (var o in obs)
            {
                var (row, l) = Linearise(o, P, col);
                var w = 1 / (o.Sd * o.Sd);
                foreach (var (i, ai) in row) { b[i] += ai * w * l; foreach (var (j, aj) in row) N[i, j] += ai * w * aj; }
            }
            var dx = Solve(N, b);
            for (var k = 0; k < free.Count; k++) { var p = P[free[k]]; P[free[k]] = (p.E + dx[2 * k], p.N + dx[2 * k + 1]); }
            if (dx.Length == 0 || dx.Max(x => Math.Abs(x)) < 1e-7) { it++; break; }
        }

        var residuals = obs.Select(o => { var v = -Misclose(o, P); return (o, v, v / o.Sd); }).ToList();
        var vpv = residuals.Sum(r => r.Item3 * r.Item3);
        var sigma0 = dof > 0 ? Math.Sqrt(vpv / dof) : double.NaN;
        var Q = u > 0 ? Inverse(N) : new double[0, 0];

        // Standard errors from the stated precisions (σ0 = 1), so one sample doesn't swing them.
        var adjusted = points.Select(p0 =>
        {
            var (e, n) = P[p0.Id];
            if (!col.TryGetValue(p0.Id, out var c)) return new AdjustedNetPoint(p0.Id, e, n, 0, 0, 0, 0, 0);
            double qee = Q[c, c], qnn = Q[c + 1, c + 1], qen = Q[c, c + 1];
            double m = (qee + qnn) / 2, r = Math.Sqrt(Math.Pow((qee - qnn) / 2, 2) + qen * qen);
            var theta = (Math.Atan2(2 * qen, qnn - qee) / 2 + Math.PI) % Math.PI;
            return new AdjustedNetPoint(p0.Id, e, n, Math.Sqrt(qee), Math.Sqrt(qnn), Math.Sqrt(m + r), Math.Sqrt(Math.Max(0, m - r)), theta);
        }).ToList();
        return new NetworkResult(adjusted, residuals, sigma0, dof, it);
    }

    /// <summary>
    /// Turn a traverse into a network. A link traverse gets fixed backsight and foresight points 1 km out
    /// along the given azimuths; a loop is oriented by holding its backsight azimuth.
    /// </summary>
    public static (List<NetPoint> Points, List<Observation> Obs) TraverseNetwork(TraverseInput t, IReadOnlyList<Pt> approx, double sdAngle, Func<double, double> sdDistance)
    {
        var st = t.Stations;
        var loop = t.Kind == TraverseKind.Loop;
        string Id(int i) => "#" + ((i % st.Count) + st.Count) % st.Count;
        var pts = st.Select((_, i) => new NetPoint(Id(i), approx[i].E, approx[i].N, i == 0 || (!loop && i == st.Count - 1))).ToList();
        var obs = new List<Observation>();
        var nLegs = loop ? st.Count : st.Count - 1;
        var hasFs = false;
        if (loop) obs.Add(new AzimuthObs(Id(0), Id(-1), t.BacksightAzimuth, 1e-10, Datum: true));
        else
        {
            var bs = Cogo.Forward(t.Start, t.BacksightAzimuth, 1000);
            pts.Add(new NetPoint("BS", bs.E, bs.N, true));
            if (t.End is { } end && t.EndAzimuth is { } fa && st[^1].Angle is not null)
            {
                var fs = Cogo.Forward(end, fa, 1000);
                pts.Add(new NetPoint("FS", fs.E, fs.N, true));
                hasFs = true;
            }
            pts[st.Count - 1] = pts[st.Count - 1] with { E = t.End!.Value.E, N = t.End!.Value.N };
        }
        for (var i = 0; i < st.Count; i++)
        {
            var from = loop ? Id(i - 1) : i == 0 ? "BS" : Id(i - 1);
            var to = loop ? Id(i + 1) : i == st.Count - 1 ? "FS" : Id(i + 1);
            if (st[i].Angle is { } a && (to != "FS" || hasFs)) obs.Add(new AngleObs(Id(i), from, to, a, sdAngle));
            if (i < nLegs) obs.Add(new DistanceObs(Id(i), Id(i + 1), st[i].Distance!.Value * t.Scale, sdDistance(st[i].Distance!.Value)));
        }
        return (pts, obs);
    }

    private static IEnumerable<string> Ids(Observation o) => o switch
    {
        AngleObs a => [a.At, a.From, a.To],
        DistanceObs d => [d.From, d.To],
        AzimuthObs z => [z.From, z.To],
        _ => [],
    };

    /// <summary>computed − observed</summary>
    private static double Misclose(Observation o, Dictionary<string, (double E, double N)> P)
    {
        Pt G(string id) => new(P[id].E, P[id].N);
        return o switch
        {
            DistanceObs d => Cogo.Distance(G(d.From), G(d.To)) - d.Value,
            AzimuthObs z => Angles.Wrap(Cogo.Azimuth(G(z.From), G(z.To)) - z.Value),
            AngleObs a => Angles.Wrap(Cogo.Azimuth(G(a.At), G(a.To)) - Cogo.Azimuth(G(a.At), G(a.From)) - a.Value),
            _ => throw new ArgumentException("Unknown observation"),
        };
    }

    private static (List<(int Col, double Value)> Row, double L) Linearise(Observation o, Dictionary<string, (double E, double N)> P, Dictionary<string, int> col)
    {
        var row = new Dictionary<int, double>();
        void Add(string id, double aE, double aN)
        {
            if (!col.TryGetValue(id, out var c)) return;
            row[c] = row.GetValueOrDefault(c) + aE;
            row[c + 1] = row.GetValueOrDefault(c + 1) + aN;
        }
        void AzRow(string a, string b, double s)   // ∂ azimuth(a→b)
        {
            var (ae, an) = P[a]; var (be, bn) = P[b];
            double dE = be - ae, dN = bn - an, d2 = dE * dE + dN * dN;
            Add(b, s * dN / d2, -s * dE / d2);
            Add(a, -s * dN / d2, s * dE / d2);
        }
        switch (o)
        {
            case DistanceObs d:
                var (fe, fn) = P[d.From]; var (te, tn) = P[d.To];
                var len = Math.Sqrt((te - fe) * (te - fe) + (tn - fn) * (tn - fn));
                Add(d.To, (te - fe) / len, (tn - fn) / len);
                Add(d.From, -(te - fe) / len, -(tn - fn) / len);
                break;
            case AzimuthObs z: AzRow(z.From, z.To, 1); break;
            case AngleObs a: AzRow(a.At, a.To, 1); AzRow(a.At, a.From, -1); break;
        }
        return (row.Select(kv => (kv.Key, kv.Value)).ToList(), -Misclose(o, P));
    }

    private static double[] Solve(double[,] A, double[] b)
    {
        var n = b.Length;
        var M = new double[n, n + 1];
        for (var i = 0; i < n; i++) { for (var j = 0; j < n; j++) M[i, j] = A[i, j]; M[i, n] = b[i]; }
        for (var c = 0; c < n; c++)
        {
            var p = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[p, c])) p = r;
            if (Math.Abs(M[p, c]) < 1e-14) throw new TraverseException("The network is not fully determined: check the fixed points and observations");
            if (p != c) for (var k = 0; k <= n; k++) (M[c, k], M[p, k]) = (M[p, k], M[c, k]);
            for (var r = 0; r < n; r++)
            {
                if (r == c) continue;
                var f = M[r, c] / M[c, c];
                for (var k = c; k <= n; k++) M[r, k] -= f * M[c, k];
            }
        }
        var x = new double[n];
        for (var i = 0; i < n; i++) x[i] = M[i, n] / M[i, i];
        return x;
    }

    private static double[,] Inverse(double[,] A)
    {
        var n = A.GetLength(0);
        var inv = new double[n, n];
        for (var j = 0; j < n; j++)
        {
            var e = new double[n]; e[j] = 1;
            var colv = Solve(A, e);
            for (var i = 0; i < n; i++) inv[i, j] = colv[i];
        }
        return inv;
    }
}
