using System.IO;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Core.Geoprocessing;
using ArcGIS.Desktop.Editing;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using Traverse.Core;

namespace TraversePro;

/// <summary>Writes an adjusted traverse to the project's default file geodatabase as two feature classes.</summary>
internal static class GdbWriter
{
    public static async Task<(string Points, string Legs)> WriteAsync(string baseName, TraverseInput input, TraverseResult result, AngleUnit unit, string method)
    {
        var mapView = MapView.Active ?? throw new InvalidOperationException("Open a map first.");
        var sr = await QueuedTask.Run(() => mapView.Map.SpatialReference);
        if (sr == null || sr.IsGeographic)
            throw new InvalidOperationException("The map uses latitude and longitude. Set it to the projected coordinate system your traverse is in (for example UTM).");

        var gdbPath = Project.Current.DefaultGeodatabasePath;
        if (string.IsNullOrEmpty(gdbPath) || !gdbPath.EndsWith(".gdb", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The project's default geodatabase needs to be a file geodatabase (.gdb).");

        var existing = await QueuedTask.Run(() =>
        {
            using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
            var defs = gdb.GetDefinitions<FeatureClassDefinition>();
            var set = defs.Select(d => d.GetName()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var d in defs) d.Dispose();
            return set;
        });
        var stem = SafeName(baseName);
        var pointsName = Unique(stem + "_Stations", existing);
        var legsName = Unique(stem + "_Legs", existing);

        // Create the feature classes with geoprocessing; the tools also add them to the map.
        await Gp(true, "management.CreateFeatureclass", gdbPath, pointsName, "POINT", "", "DISABLED", "DISABLED", sr);
        await Gp(true, "management.CreateFeatureclass", gdbPath, legsName, "POLYLINE", "", "DISABLED", "DISABLED", sr);
        var pts = Path.Combine(gdbPath, pointsName);
        var lns = Path.Combine(gdbPath, legsName);
        await Gp(false, "management.AddField", pts, "Station", "TEXT", null, null, 50);
        foreach (var f in new[] { "Easting", "Northing", "SigmaE_mm", "SigmaN_mm", "EllipseA_mm", "EllipseB_mm" })
            await Gp(false, "management.AddField", pts, f, "DOUBLE");
        await Gp(false, "management.AddField", lns, "FromStn", "TEXT", null, null, 50);
        await Gp(false, "management.AddField", lns, "ToStn", "TEXT", null, null, 50);
        await Gp(false, "management.AddField", lns, "Azimuth", "TEXT", null, null, 24);
        await Gp(false, "management.AddField", lns, "Distance", "DOUBLE");
        await Gp(false, "management.AddField", lns, "Method", "TEXT", null, null, 30);

        var error = await QueuedTask.Run(() =>
        {
            using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
            using var pointClass = gdb.OpenDataset<FeatureClass>(pointsName);
            using var lineClass = gdb.OpenDataset<FeatureClass>(legsName);
            string pointShape, lineShape;
            using (var d = pointClass.GetDefinition()) pointShape = d.GetShapeField();
            using (var d = lineClass.GetDefinition()) lineShape = d.GetShapeField();

            var op = new EditOperation { Name = "Add traverse " + stem, SelectNewFeatures = false };
            var p = result.Points;
            foreach (var s in p)
            {
                op.Create(pointClass, new Dictionary<string, object>
                {
                    [pointShape] = MapPointBuilderEx.CreateMapPoint(s.E, s.N, sr),
                    ["Station"] = s.Name, ["Easting"] = s.E, ["Northing"] = s.N,
                    ["SigmaE_mm"] = s.SigmaE * 1000, ["SigmaN_mm"] = s.SigmaN * 1000,
                    ["EllipseA_mm"] = s.EllipseA * 2447.7, ["EllipseB_mm"] = s.EllipseB * 2447.7,   // 95% ellipse
                });
            }
            var legCount = input.Kind == TraverseKind.Loop ? p.Count : p.Count - 1;
            for (var i = 0; i < legCount; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % p.Count];
                var line = PolylineBuilderEx.CreatePolyline(new[] { MapPointBuilderEx.CreateMapPoint(a.E, a.N, sr), MapPointBuilderEx.CreateMapPoint(b.E, b.N, sr) }, sr);
                op.Create(lineClass, new Dictionary<string, object>
                {
                    [lineShape] = line, ["FromStn"] = a.Name, ["ToStn"] = b.Name,
                    ["Azimuth"] = Angles.Format(Cogo.Azimuth(new Pt(a.E, a.N), new Pt(b.E, b.N)), unit, 1),
                    ["Distance"] = Cogo.Distance(new Pt(a.E, a.N), new Pt(b.E, b.N)),
                    ["Method"] = method,
                });
            }
            return op.Execute() ? null : op.ErrorMessage;
        });
        if (error != null) throw new InvalidOperationException(error);
        await Project.Current.SaveEditsAsync();

        // Zoom to the new stations with some room around them.
        double minE = result.Points.Min(s => s.E), maxE = result.Points.Max(s => s.E);
        double minN = result.Points.Min(s => s.N), maxN = result.Points.Max(s => s.N);
        var pad = Math.Max(20, 0.15 * Math.Max(maxE - minE, maxN - minN));
        var extent = await QueuedTask.Run(() => EnvelopeBuilderEx.CreateEnvelope(minE - pad, minN - pad, maxE + pad, maxN + pad, sr));
        await mapView.ZoomToAsync(extent, TimeSpan.FromSeconds(0.6));
        return (pointsName, legsName);
    }

    /// <summary>Run a geoprocessing tool. Only the CreateFeatureclass calls add their output to the map.</summary>
    private static async Task Gp(bool addToMap, string tool, params object[] args)
    {
        var flags = addToMap ? GPExecuteToolFlags.Default : GPExecuteToolFlags.None;
        var result = await Geoprocessing.ExecuteToolAsync(tool, Geoprocessing.MakeValueArray(args), null, CancelableProgressor.None, flags);
        if (result.IsFailed)
            throw new InvalidOperationException($"{tool} failed: " + string.Join(" ", result.Messages.Select(m => m.Text)));
    }

    /// <summary>Geodatabase names: letters, digits and underscores, starting with a letter.</summary>
    private static string SafeName(string s)
    {
        var clean = new string((s ?? "").Trim().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '_').ToArray()).Trim('_');
        if (clean.Length == 0 || !char.IsLetter(clean[0])) clean = "Traverse" + (clean.Length > 0 ? "_" + clean : "");
        return clean.Length > 40 ? clean[..40] : clean;
    }

    private static string Unique(string name, ISet<string> taken)
    {
        if (!taken.Contains(name)) return name;
        for (var i = 2; ; i++) if (!taken.Contains($"{name}_{i}")) return $"{name}_{i}";
    }
}
