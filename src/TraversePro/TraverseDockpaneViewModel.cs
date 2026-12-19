using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using Traverse.Core;

namespace TraversePro;

internal class TraverseDockpaneViewModel : DockPane
{
    private const string DockPaneId = "TraversePro_TraverseDockpane";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    protected TraverseDockpaneViewModel()
    {
        PasteCommand = new DelegateCommand(Paste);
        ExampleCommand = new DelegateCommand(LoadExample);
        ClearCommand = new DelegateCommand(() => { Rows.Clear(); Invalidate(); });
        AddCommand = new DelegateCommand(() => Rows.Add(new StationRow { Name = $"P{Rows.Count + 1}" }));
        ComputeCommand = new DelegateCommand(Compute);
        WriteCommand = new DelegateCommand(async () => await WriteAsync(), () => _last != null && !_busy);
        CopyCommand = new DelegateCommand(() => { if (!string.IsNullOrEmpty(Report)) Clipboard.SetText(Report); });
        LoadExample();
    }

    internal static void Show() => FrameworkApplication.DockPaneManager.Find(DockPaneId)?.Activate();

    /* ---------- inputs ---------- */
    public string[] KindOptions { get; } = ["Closed loop", "Link"];
    public string[] MethodOptions { get; } = ["Compass (Bowditch)", "Transit", "Least squares"];
    public string[] UnitOptions { get; } = ["D M S", "Degrees", "Gon"];

    private int _kind, _method, _unit;
    public int Kind { get => _kind; set { if (SetProperty(ref _kind, value)) { NotifyPropertyChanged(nameof(LinkVisibility)); NotifyPropertyChanged(nameof(BacksightHint)); Invalidate(); } } }
    public int Method { get => _method; set { if (SetProperty(ref _method, value)) { NotifyPropertyChanged(nameof(LsqVisibility)); Invalidate(); } } }
    public int Unit { get => _unit; set { var old = _unit; if (SetProperty(ref _unit, value)) ConvertAngles((AngleUnit)old, (AngleUnit)value); } }

    public Visibility LinkVisibility => _kind == 1 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LsqVisibility => _method == 2 ? Visibility.Visible : Visibility.Collapsed;
    public string BacksightHint => _kind == 0 ? "From the first station to the last" : "From the start to its backsight";

    private string _startE = "", _startN = "", _bs = "", _endE = "", _endN = "", _fs = "", _scale = "1";
    private string _sdA = "5", _sdMm = "2", _sdPpm = "2", _tolK = "10", _tolP = "10000", _name = "Traverse";
    public string StartE { get => _startE; set => SetAndInvalidate(ref _startE, value); }
    public string StartN { get => _startN; set => SetAndInvalidate(ref _startN, value); }
    public string Backsight { get => _bs; set => SetAndInvalidate(ref _bs, value); }
    public string EndE { get => _endE; set => SetAndInvalidate(ref _endE, value); }
    public string EndN { get => _endN; set => SetAndInvalidate(ref _endN, value); }
    public string EndAzimuth { get => _fs; set => SetAndInvalidate(ref _fs, value); }
    public string Scale { get => _scale; set => SetAndInvalidate(ref _scale, value); }
    public string SdAngle { get => _sdA; set => SetAndInvalidate(ref _sdA, value); }
    public string SdMm { get => _sdMm; set => SetAndInvalidate(ref _sdMm, value); }
    public string SdPpm { get => _sdPpm; set => SetAndInvalidate(ref _sdPpm, value); }
    public string TolPerRootN { get => _tolK; set => SetAndInvalidate(ref _tolK, value); }
    public string TolRatio { get => _tolP; set => SetAndInvalidate(ref _tolP, value); }
    public string LayerName { get => _name; set => SetProperty(ref _name, value); }

    public ObservableCollection<StationRow> Rows { get; } = [];

    /* ---------- outputs ---------- */
    private string _report = "", _status = "";
    private bool _pass, _busy;
    public string Report { get => _report; set => SetProperty(ref _report, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool Pass { get => _pass; set => SetProperty(ref _pass, value); }
    public ObservableCollection<ResultRow> Results { get; } = [];

    public ICommand PasteCommand { get; }
    public ICommand ExampleCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand ComputeCommand { get; }
    public ICommand WriteCommand { get; }
    public ICommand CopyCommand { get; }

    private (TraverseInput Input, TraverseResult Result, AngleUnit Unit, AdjustmentMethod Method)? _last;

    private void SetAndInvalidate(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
    {
        if (SetProperty(ref field, value, name)) Invalidate();
    }

    /// <summary>Any change to the inputs makes the last result stale.</summary>
    private void Invalidate()
    {
        if (_last == null) return;
        _last = null;
        Status = "Inputs changed: compute again before writing to the map.";
        CommandManager.InvalidateRequerySuggested();
    }

    /* ---------- field book ---------- */
    private void Paste()
    {
        var rows = FieldBook.ParseRows(Clipboard.ContainsText() ? Clipboard.GetText() : "");
        if (rows.Count == 0) { Status = "The clipboard has no stations. Copy lines of: name, angle, distance."; return; }
        Rows.Clear();
        foreach (var (n, a, d) in rows) Rows.Add(new StationRow { Name = n, Angle = a, Distance = d });
        Status = $"Pasted {rows.Count} stations.";
        Invalidate();
    }

    private void LoadExample()
    {
        // A six-station loop on KSA-GRF17 / UTM 38N; the same example as the Traverse web app.
        _kind = 0; _unit = 0;
        NotifyPropertyChanged(nameof(Kind)); NotifyPropertyChanged(nameof(Unit)); NotifyPropertyChanged(nameof(LinkVisibility));
        StartE = "669450.000"; StartN = "2734270.000"; Backsight = "164 40 52";
        Rows.Clear();
        foreach (var (n, a, d) in new[] {
            ("CP1", "248 21 06", "160.480"), ("CP2", "234 53 23", "176.739"), ("CP3", "264 08 52", "161.362"),
            ("CP4", "250 51 05", "175.861"), ("CP5", "227 59 36", "87.631"), ("CP6", "213 46 04", "82.891") })
            Rows.Add(new StationRow { Name = n, Angle = a, Distance = d });
        Status = "Example loaded. Press Compute.";
        Invalidate();
    }

    private void ConvertAngles(AngleUnit from, AngleUnit to)
    {
        string Conv(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || !Angles.TryParse(s, from, out var r, out _)) return s;
            return to switch
            {
                AngleUnit.Gon => (r * 200 / Math.PI).ToString("F5", Inv),
                AngleUnit.Degrees => (r * Angles.Rho).ToString("F6", Inv),
                _ => Angles.Format(r, AngleUnit.Dms, 1).Replace('°', ' ').Replace('′', ' ').Replace("″", "").Replace(".0", ""),
            };
        }
        Backsight = Conv(Backsight);
        EndAzimuth = Conv(EndAzimuth);
        foreach (var r in Rows) r.Angle = Conv(r.Angle);
        if (FieldBook.TryNumber(SdAngle, out var sd)) SdAngle = (from, to) switch
        {
            (not AngleUnit.Gon, AngleUnit.Gon) => (sd * Angles.Second / Angles.Cc).ToString("F1", Inv),
            (AngleUnit.Gon, not AngleUnit.Gon) => (sd * Angles.Cc / Angles.Second).ToString("F1", Inv),
            _ => SdAngle,
        };
        Invalidate();
    }

    /* ---------- compute ---------- */
    private void Compute()
    {
        Results.Clear();
        _last = null;
        try
        {
            var unit = (AngleUnit)_unit;
            var method = (AdjustmentMethod)_method;
            var link = _kind == 1;
            double Num(string s, string what) => FieldBook.TryNumber(s, out var v) ? v : throw new TraverseException($"Enter the {what}.");
            double Ang(string s, string what) => Angles.TryParse(s, unit, out var r, out var err) ? r : throw new TraverseException($"{what}: {err}");

            if (Rows.Count == 0) throw new TraverseException("Add stations first, or paste them from a field book.");
            var stations = Rows.Select((r, i) =>
            {
                var name = string.IsNullOrWhiteSpace(r.Name) ? $"{i + 1}" : r.Name.Trim();
                var last = link && i == Rows.Count - 1;
                double? angle = last && string.IsNullOrWhiteSpace(r.Angle) ? null : Ang(r.Angle, $"Angle at {name}");
                double? dist = last ? null : Num(r.Distance, $"distance from {name}");
                return new Station(name, angle, dist);
            }).ToList();

            var scale = Num(Scale, "distance scale factor");
            if (scale is < 0.9 or > 1.1) throw new TraverseException("Use a distance scale factor between 0.9 and 1.1.");
            var input = new TraverseInput(
                link ? TraverseKind.Link : TraverseKind.Loop,
                new Pt(Num(StartE, "start easting"), Num(StartN, "start northing")),
                Ang(Backsight, "Backsight azimuth"),
                stations,
                link ? new Pt(Num(EndE, "end easting"), Num(EndN, "end northing")) : null,
                link && !string.IsNullOrWhiteSpace(EndAzimuth) ? Ang(EndAzimuth, "End azimuth") : null,
                scale);

            var sdA = Angles.SmallToRadians(FieldBook.TryNumber(SdAngle, out var a) ? a : 5, unit);
            double mm = FieldBook.TryNumber(SdMm, out var m) ? m : 2, ppm = FieldBook.TryNumber(SdPpm, out var p) ? p : 2;
            var res = TraverseSolver.Solve(input, method, sdA, d => mm / 1000 + ppm * 1e-6 * d);

            _last = (input, res, unit, method);
            Report = BuildReport(input, res, unit, method);
            foreach (var s in res.Points)
                Results.Add(new ResultRow(s.Name, s.E.ToString("F3", Inv), s.N.ToString("F3", Inv),
                    method == AdjustmentMethod.LeastSquares ? (s.SigmaE * 1000).ToString("F1", Inv) : "",
                    method == AdjustmentMethod.LeastSquares ? (s.SigmaN * 1000).ToString("F1", Inv) : "",
                    method == AdjustmentMethod.LeastSquares ? $"{s.EllipseA * 2447.7:F1} / {s.EllipseB * 2447.7:F1}" : ""));
            Status = Pass ? "Within tolerance. You can write it to the map." : "Outside tolerance: check the field book before using these coordinates.";
        }
        catch (Exception ex) when (ex is TraverseException or FormatException)
        {
            Report = "";
            Pass = false;
            Status = "Can't compute: " + ex.Message;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private string BuildReport(TraverseInput t, TraverseResult r, AngleUnit unit, AdjustmentMethod method)
    {
        var small = unit == AngleUnit.Gon ? Angles.Cc : Angles.Second;
        var smallUnit = unit == AngleUnit.Gon ? " cc" : "″";
        var k = FieldBook.TryNumber(TolPerRootN, out var kk) ? kk : 10;
        var need = FieldBook.TryNumber(TolRatio, out var nn) ? nn : 10000;
        var limit = r.AngleCount > 0 ? k * Math.Sqrt(r.AngleCount) * small : (double?)null;
        var okA = r.AngularMisclosure is not { } w || limit is not { } lim || Math.Abs(w) <= lim;
        var okL = r.Precision >= need;
        Pass = okA && okL;

        string Ratio(double x) => double.IsInfinity(x) ? "perfect" : "1 : " + Math.Round(x).ToString("N0", Inv);
        var b = new StringBuilder();
        b.AppendLine($"{(t.Kind == TraverseKind.Loop ? "Closed loop" : "Link traverse")}, {MethodOptions[(int)method].ToLowerInvariant()}, {t.Stations.Count} stations");
        b.AppendLine(Pass ? "WITHIN TOLERANCE" : "OUTSIDE TOLERANCE");
        b.AppendLine($"Precision           {Ratio(r.Precision)}   (required 1 : {need.ToString("N0", Inv)})");
        if (r.AngularMisclosure is { } am)
            b.AppendLine($"Angular misclosure  {Angles.FormatSmall(am, unit)}   (limit ±{limit!.Value / small:F1}{smallUnit} = {k}{smallUnit}√{r.AngleCount}); each angle {Angles.FormatSmall(r.AngleCorrection, unit, 2)}");
        else
            b.AppendLine("Angular misclosure  not checked (add the end angle and foresight azimuth)");
        b.AppendLine($"Linear misclosure   {r.LinearMisclosure * 1000:F1} mm   (ΔE {r.MisE * 1000:F1}, ΔN {r.MisN * 1000:F1})");
        b.AppendLine($"Length              {r.Length:F3} m" + (Math.Abs(t.Scale - 1) > 1e-12 ? $"   (grid, scale factor {t.Scale:F8})" : ""));
        if (r.Sigma0 is { } s0)
            b.AppendLine($"Least squares       σ0 {s0:F2} (about 1 when the stated precisions are right), redundancy {r.Redundancy}");
        b.AppendLine();
        b.AppendLine("Leg            Azimuth          Distance        ΔE         ΔN");
        foreach (var l in r.Legs)
            b.AppendLine($"{(l.From + " → " + l.To),-14} {Angles.Format(l.Azimuth, unit, unit == AngleUnit.Dms ? 1 : 0),-16} {l.Distance,10:F3} {l.DE,10:F3} {l.DN,10:F3}");
        return b.ToString().Replace('\u2212', '-');
    }

    /* ---------- write ---------- */
    private async Task WriteAsync()
    {
        if (_last is not { } last) return;
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            Status = "Writing to the project geodatabase…";
            var names = await GdbWriter.WriteAsync(LayerName, last.Input, last.Result, last.Unit, MethodOptions[(int)last.Method]);
            Status = $"Added {names.Points} and {names.Legs} to the map.";
        }
        catch (Exception ex)
        {
            Status = "Couldn't write: " + ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
