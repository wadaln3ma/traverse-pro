<p align="center"><img src="src/TraversePro/Images/Traverse32.png" width="64" alt=""></p>
<h1 align="center">Traverse for ArcGIS Pro</h1>
<p align="center"><b>Enter a survey traverse, adjust it, and put the stations on the map, without leaving ArcGIS Pro.</b><br>
Compass · transit · least squares · error ellipses · writes to your geodatabase</p>
<p align="center">
  <a href="https://github.com/wadaln3ma/traverse-pro/releases/latest"><b>Download the add-in</b></a> ·
  <a href="https://github.com/wadaln3ma/traverse-pro/actions/workflows/ci.yml"><img src="https://github.com/wadaln3ma/traverse-pro/actions/workflows/ci.yml/badge.svg" alt="ci"></a> ·
  <a href="https://wadaln3ma.github.io/traverse/">Web version</a>
</p>

---

Surveyors usually adjust a traverse in one program and then import the coordinates into GIS. This add-in
does both in ArcGIS Pro: type or paste the field book, see the misclosure and whether it meets your
tolerance, then write the adjusted stations and legs straight into the project geodatabase.

## What it does

- **Closed loops and link traverses**, with or without a closing azimuth
- **Three adjustments:** compass (Bowditch), transit, and **least squares** with σ₀, standard errors and 95% error ellipses
- **Tolerance check:** angular misclosure against `k√n`, and precision against your required ratio
- **Angles** as D M S (`123 45 30`, `123°45'30"` or `123.4530`), decimal degrees or **gon**; switching unit converts what you've typed
- **Paste** straight from a field book or spreadsheet: one station per line, name, angle, distance
- **Ground to grid** scale factor for the distances
- **Write to the map:** a `_Stations` point class (coordinates, σE, σN, ellipse axes) and a `_Legs` line class
  (azimuth, distance, method), created in the project's default geodatabase in the map's coordinate system, then zoomed to

## Install

1. Download `TraversePro.esriAddinX` from the [latest release](https://github.com/wadaln3ma/traverse-pro/releases/latest).
2. Double-click it, or in ArcGIS Pro go to **Settings → Add-In Manager → Add from file**.
3. Restart ArcGIS Pro. A **Traverse** tab appears on the ribbon.

**Compatibility:** built for ArcGIS Pro **3.4**, so it runs on 3.4 and every later 3.x release.
Pro loads add-ins built for its own version or an earlier one, so it won't load in 3.0–3.3.

## Use it

1. Set the map to the projected coordinate system your traverse is in, for example KSA-GRF17 / UTM 38N.
2. Open **Traverse → Traverse**. Press **Example** to try it with a six-station loop.
3. Enter the start point, backsight azimuth and stations, or press **Paste**, then **Compute**.
4. Check the report, then **Write stations and legs**.

## How it's built

```
src/Traverse.Core     the survey maths: plain .NET 8, no ArcGIS dependency
tests/…Tests          25 xUnit tests, run on Linux at every push
src/TraversePro       the ArcGIS Pro add-in: ribbon button, dockpane (WPF, MVVM), geodatabase writer
```

Keeping the engine separate means it is tested without ArcGIS, and the same code could drive a web API or
a command-line tool. The add-in itself is thin: it reads the dockpane, calls the engine, and writes the result
with geoprocessing (`CreateFeatureclass`, `AddField`) and one `EditOperation`, all on Pro's worker thread
(`QueuedTask`).

The engine is a port of the [Traverse web app](https://github.com/wadaln3ma/traverse) and passes the same
tests: perfect observations must return the true coordinates, noisy loops must always close, a worked example
matches an independent calculation, and over 400 simulated traverses σ₀² must average 1.

### Build it yourself

You need Windows, the .NET 8 SDK, and Visual Studio 2022 or JetBrains Rider (using Visual Studio's MSBuild).
ArcGIS Pro does not have to be installed to build: the Pro SDK comes from the `Esri.ArcGISPro.Extensions30`
NuGet package. Esri's packaging step needs Visual Studio's MSBuild, so `dotnet build` compiles the code but
can't produce the `.esriAddinX`.

```powershell
msbuild src/TraversePro/TraversePro.csproj /restore /p:Configuration=Release
dotnet test tests/Traverse.Core.Tests          # the engine tests run anywhere, including macOS and Linux
```

Every push is built on GitHub's Windows runners, and tagging a version (`v1.0.0`) attaches the add-in to a release.

## Licence

MIT. Check critical results independently before relying on them.
