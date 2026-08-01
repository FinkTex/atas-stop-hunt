# Stop-Hunt-Indikator — Implementierungsplan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ein ATAS-Indikator für NQ, der Liquiditäts-Pools erkennt, Stop-Hunts über einen Zustandsautomaten bestätigt und sie mit einem Orderflow-Score 0–10 im Chart darstellt.

**Architecture:** Zwei Assemblies. `StopHunt.Core` enthält die gesamte Fachlogik als reine POCO-Pipeline ohne jede ATAS-Referenz — dadurch mit synthetischen Bars unit-testbar. `StopHunt` ist ein dünner Adapter, der `IndicatorCandle` in `Core.Bar` übersetzt, die Settings als ATAS-Properties exponiert und die Ergebnisse zeichnet. Die Trennung wird vom Compiler erzwungen, nicht von Disziplin.

**Tech Stack:** .NET 10 (`net10.0` für Core, `net10.0-windows` für den Adapter), C# 13, xUnit, ATAS 8.0.14.396.

**Maßgebliche Spec:** [`docs/superpowers/specs/2026-08-01-stop-hunt-indicator-design.md`](../specs/2026-08-01-stop-hunt-indicator-design.md)

## Global Constraints

- **Target Frameworks:** `StopHunt.Core` → `net10.0`. `StopHunt` → `net10.0-windows`. `StopHunt.Core.Tests` → `net10.0`.
- **`StopHunt.Core` darf keine Referenz auf irgendeine ATAS- oder OFT-Assembly haben.** Das ist die zentrale Architekturregel. Wird sie gebrochen, sind die Tests nicht mehr ohne ATAS lauffähig.
- **ATAS-Referenzen** (`ATAS.Indicators.dll`, `ATAS.Indicators.Technical.dll`, `ATAS.DataFeedsCore.dll`, `ATAS.Types.dll`, `OFT.Rendering.dll`, `OFT.Attributes.dll`, `Utils.Common.dll`) aus `C:\Program Files (x86)\ATAS Platform` mit `<Private>false</Private>`.
- **Deploy-Ziel:** `%APPDATA%\ATAS\Indicators\` — beide DLLs (`StopHunt.dll`, `StopHunt.Core.dll`).
- **Kein `static` State** irgendwo im Projekt. ATAS instanziiert Indikatoren pro Chart mehrfach.
- **Sprache:** Code, Bezeichner, Kommentare und Commit-Messages englisch. Auch die Beschriftungen im ATAS-Einstellungsdialog sind englisch. Settings-Gruppen: `Modules`, `Pools`, `Sessions`, `Sweep`, `Score`, `Display`.
- **Keine festverdrahteten Zahlen in der Logik.** Jeder Parameter aus der Spec lebt in `StopHuntSettings` und ist im ATAS-Dialog änderbar. Eine Zahl, die nur im Quelltext steht, ist ein Fehler. *Abgrenzung:* Das gilt für Tuning-Parameter — alles, was der Nutzer beim Kalibrieren drehen können muss. Reine Darstellungs-Konstanten (Deckkraft-Bereiche, Marker-Pixelmaße) bleiben benannte `const`-Werte im Renderer; sie in den Dialog zu heben, würde ihn zumüllen, und der Nutzer hat die Darstellung ausdrücklich schlank gewollt.
- **Zielinstrument NQ**, Tick 0,25. Alle Tick-Defaults sind darauf kalibriert.
- **ATAS sperrt geladene DLLs.** Vor jedem Build, der nach `%APPDATA%` deployt, muss ATAS geschlossen sein.
- **TDD:** Test zuerst, laufen lassen und Fehlschlag bestätigen, minimal implementieren, laufen lassen, committen. Jede Aufgabe endet mit grünen Tests und einem Commit.

## Aufgabenübersicht

| # | Aufgabe | Ergebnis |
|---|---|---|
| 1 | Toolchain + API-Sondierung | .NET 10 SDK, Solution, ein Zwei-Assembly-Probe-Indikator lädt in ATAS |
| 2 | Kern-Datentypen + BarBuilder | `Bar`, `PriceLevel`, Enums, `LiquidityPool`, Test-Helfer |
| 3 | `StopHuntSettings` | Alle Parameter mit NQ-Defaults |
| 4 | Pool-Stärke | `PoolStrengthCalculator` |
| 5 | `SwingPoolDetector` | Fraktale + Equal-High/Low-Clustering |
| 6 | `PoolRegistry` | Merging, Berührungszählung, Prominenz, Ausaltern |
| 7 | `SessionPoolDetector` | ONH/ONL, IB, RTH |
| 8 | `ReferenceLevelDetector` | PDH/PDL/PDC, PWH/PWL |
| 9 | `SweepTracker` | Zustandsautomat |
| 10 | `OrderflowScorer` | Metriken + Score |
| 11 | `StopHuntEngine` | Pipeline-Verdrahtung, Ende-zu-Ende-Test |
| 12 | ATAS-Settings-Properties | ~45 Properties mit `[Display]` |
| 13 | ATAS-Adapter `OnCalculate` | `IndicatorCandle` → `Core.Bar` |
| 14 | `PoolLineRenderer` | Pool-Linien |
| 15 | `SweepRenderer` | Sweep-Zonen + Marker |
| 16 | Deploy + manuelle Abnahme | Läuft im echten NQ-Chart |

Aufgaben 2–11 laufen komplett ohne ATAS. Nur 1, 12–16 berühren die Plattform.

---

### Task 1: Toolchain und API-Sondierung

Diese Aufgabe baut **keine Fachlogik**. Ihr einziger Zweck ist, drei Unsicherheiten zu beseitigen, bevor irgendetwas darauf aufbaut: Läuft der Build? Lädt ATAS eine Indikator-DLL mit einer zweiten Assembly daneben? Und wie heißen die API-Signaturen wirklich?

**Files:**
- Create: `StopHunt.sln`
- Create: `src/StopHunt.Core/StopHunt.Core.csproj`
- Create: `src/StopHunt.Core/Probe.cs`
- Create: `src/StopHunt/StopHunt.csproj`
- Create: `src/StopHunt/ProbeIndicator.cs`
- Create: `tests/StopHunt.Core.Tests/StopHunt.Core.Tests.csproj`
- Create: `docs/atas-api-notes.md`
- Create: `Directory.Build.props`
- Create: `deploy.ps1`

**Interfaces:**
- Consumes: nichts
- Produces: die Projektstruktur und `docs/atas-api-notes.md` — Letzteres ist die verifizierte API-Referenz, gegen die Tasks 12–15 geschrieben werden.

- [ ] **Step 1: .NET 10 SDK installieren**

```powershell
winget install Microsoft.DotNet.SDK.10
```

Windows fragt nach Admin-Rechten. Danach eine neue Shell öffnen (PATH-Aktualisierung).

- [ ] **Step 2: Installation verifizieren**

Run: `dotnet --list-sdks`
Expected: eine Zeile beginnend mit `10.`

Läuft das nicht, ist alles Weitere blockiert. Nicht weitermachen, sondern die Installation reparieren.

- [ ] **Step 3: `Directory.Build.props` anlegen**

```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AtasPath>C:\Program Files (x86)\ATAS Platform</AtasPath>
    <AtasDeployPath>$(AppData)\ATAS\Indicators</AtasDeployPath>
  </PropertyGroup>
</Project>
```

- [ ] **Step 4: Core-Projekt anlegen**

`src/StopHunt.Core/StopHunt.Core.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

`src/StopHunt.Core/Probe.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>Placeholder proving the Core assembly loads alongside the indicator. Removed in Task 2.</summary>
public static class Probe
{
    public static string Marker => "StopHunt.Core loaded";
}
```

- [ ] **Step 5: Adapter-Projekt anlegen**

`src/StopHunt/StopHunt.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\StopHunt.Core\StopHunt.Core.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Reference Include="ATAS.Indicators">
      <HintPath>$(AtasPath)\ATAS.Indicators.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="ATAS.Indicators.Technical">
      <HintPath>$(AtasPath)\ATAS.Indicators.Technical.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="ATAS.DataFeedsCore">
      <HintPath>$(AtasPath)\ATAS.DataFeedsCore.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="ATAS.Types">
      <HintPath>$(AtasPath)\ATAS.Types.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="OFT.Rendering">
      <HintPath>$(AtasPath)\OFT.Rendering.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="OFT.Attributes">
      <HintPath>$(AtasPath)\OFT.Attributes.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Utils.Common">
      <HintPath>$(AtasPath)\Utils.Common.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

`<EnableDynamicLoading>true</EnableDynamicLoading>` sorgt dafür, dass die Abhängigkeiten des Plugins mit ins Ausgabeverzeichnis kommen — genau das, was ein Plugin-Host braucht.

- [ ] **Step 6: Test-Projekt anlegen**

`tests/StopHunt.Core.Tests/StopHunt.Core.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\StopHunt.Core\StopHunt.Core.csproj" />
  </ItemGroup>
</Project>
```

**Wichtig:** Dieses Projekt referenziert `StopHunt.Core`, **niemals** `StopHunt`. Sonst zieht es die ATAS-Assemblies in den Testlauf.

- [ ] **Step 7: Solution anlegen und bauen**

```powershell
dotnet new sln -n StopHunt
dotnet sln add src/StopHunt.Core/StopHunt.Core.csproj src/StopHunt/StopHunt.csproj tests/StopHunt.Core.Tests/StopHunt.Core.Tests.csproj
dotnet build
```

Expected: Build erfolgreich, keine Warnungen (`TreatWarningsAsErrors` ist an).

- [ ] **Step 8: API-Signaturen per Reflection dokumentieren**

Ein Wegwerf-Konsolenprojekt, das die echten Signaturen ausgibt. Das ersetzt Raten durch Wissen.

```powershell
dotnet new console -o tools/ApiProbe -f net10.0
dotnet sln add tools/ApiProbe/ApiProbe.csproj
```

`tools/ApiProbe/Program.cs`:

```csharp
using System.Reflection;

var atas = @"C:\Program Files (x86)\ATAS Platform";
var asm = Assembly.LoadFrom(Path.Combine(atas, "ATAS.Indicators.dll"));

string[] wanted = ["Indicator", "IndicatorCandle", "PriceVolumeInfo", "InstrumentInfo"];

foreach (var name in wanted)
{
    var t = asm.GetTypes().FirstOrDefault(x => x.Name == name);
    if (t is null) { Console.WriteLine($"### {name}: NOT FOUND"); continue; }

    Console.WriteLine($"### {t.FullName}  (base: {t.BaseType?.Name})");
    foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                       .OrderBy(m => m.Name))
        Console.WriteLine($"  {m.MemberType,-8} {m}");
    Console.WriteLine();
}

var rendering = Assembly.LoadFrom(Path.Combine(atas, "OFT.Rendering.dll"));
foreach (var name in new[] { "RenderContext", "RenderPen", "RenderFont" })
{
    var t = rendering.GetTypes().FirstOrDefault(x => x.Name == name);
    if (t is null) { Console.WriteLine($"### {name}: NOT FOUND"); continue; }
    Console.WriteLine($"### {t.FullName}");
    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                       .OrderBy(m => m.Name))
        Console.WriteLine($"  {m}");
    Console.WriteLine();
}
```

Run: `dotnet run --project tools/ApiProbe > docs/atas-api-notes.md`

- [ ] **Step 9: API-Notizen sichten und die offenen Fragen beantworten**

`docs/atas-api-notes.md` durchsehen und am Kopf der Datei die folgenden Fragen mit den gefundenen Signaturen beantworten. Diese sechs Antworten sind der eigentliche Ertrag dieser Aufgabe:

1. Exakte Signatur von `OnCalculate` — Parameter und Rückgabetyp.
2. Exakte Signatur von `OnRender` — heißt der zweite Parameter `DrawingLayouts`?
3. Wie kommt man von `Indicator` an eine Candle? `GetCandle(int)`? Rückgabetyp?
4. Welche Member hat `IndicatorCandle` für den Footprint? `GetAllPriceLevels()`? Was liefert es — `IEnumerable<PriceVolumeInfo>`?
5. Welche Properties hat `PriceVolumeInfo` für Preis, Bid- und Ask-Volumen?
6. Wie kommt man an `TickSize` und an die Zeitzone/den Zeitstempel einer Candle?

Weicht etwas von den Annahmen in Tasks 12–15 ab, werden **dort** die Signaturen angepasst — die Fachlogik in Core bleibt davon unberührt.

- [ ] **Step 10: Probe-Indikator schreiben**

`src/StopHunt/ProbeIndicator.cs` — die Signaturen aus Step 9 einsetzen, falls sie abweichen:

```csharp
using ATAS.Indicators;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;
using System.Drawing;

namespace StopHunt;

/// <summary>
/// Throwaway probe. Proves three things at once: the build works, ATAS loads a
/// two-assembly indicator, and the render pipeline reaches the chart.
/// Deleted in Task 13.
/// </summary>
[DisplayName("StopHunt Probe")]
public class ProbeIndicator : Indicator
{
    private decimal _lastClose;

    public ProbeIndicator() : base(true)
    {
        DenyToChangePanel = true;
        EnableCustomDrawing = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final);
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        _lastClose = GetCandle(bar).Close;
    }

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        if (ChartInfo is null || _lastClose == 0m)
            return;

        var y = ChartInfo.GetYByPrice(_lastClose);
        using var pen = new RenderPen(Color.Orange, 2);
        context.DrawLine(pen, Container.Region.Left, y, Container.Region.Right, y);

        // Proves StopHunt.Core resolved at runtime, not just at compile time.
        context.DrawString(Probe.Marker, new RenderFont("Arial", 12), Color.Orange,
                           Container.Region.Left + 10, Container.Region.Top + 10);
    }
}
```

- [ ] **Step 11: Deploy-Skript schreiben**

`deploy.ps1`:

```powershell
param([switch]$SkipBuild)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:APPDATA 'ATAS\Indicators'

if (Get-Process -Name 'OFT.Platform' -ErrorAction SilentlyContinue) {
    Write-Error 'ATAS is running and locks the indicator DLLs. Close ATAS and retry.'
}

if (-not $SkipBuild) { dotnet build -c Release }

$out = 'src/StopHunt/bin/Release/net10.0-windows'
foreach ($dll in 'StopHunt.dll', 'StopHunt.Core.dll') {
    Copy-Item (Join-Path $out $dll) $target -Force
    Write-Host "deployed $dll"
}
```

Der laufende ATAS-Prozess wird bewusst als harter Fehler behandelt statt als Warnung — ein halb kopiertes Deploy ist schwerer zu diagnostizieren als ein abgebrochenes.

- [ ] **Step 12: Deployen und in ATAS laden**

```powershell
./deploy.ps1
```

Dann ATAS starten, einen NQ-Chart öffnen, „StopHunt Probe" als Indikator hinzufügen.

Expected:
- Der Indikator taucht in der Indikatorliste auf.
- Eine orange Linie liegt auf dem letzten Close.
- Oben links steht „StopHunt.Core loaded".

**Der Text ist der eigentliche Test.** Erscheint die Linie, aber nicht der Text, lädt ATAS die zweite Assembly nicht — dann muss die Architektur auf ein einziges Projekt zurückfallen, bevor Task 2 beginnt. Erscheint gar nichts, ATAS-Log unter `%APPDATA%\ATAS\Logs` prüfen.

- [ ] **Step 13: Ergebnis in den API-Notizen festhalten**

An den Kopf von `docs/atas-api-notes.md`:

```markdown
## Verifiziert am <Datum>

- Zwei-Assembly-Deploy (StopHunt.dll + StopHunt.Core.dll): FUNKTIONIERT / FUNKTIONIERT NICHT
- ATAS-Version: 8.0.14.396
```

- [ ] **Step 14: Commit**

```bash
git add -A
git commit -m "Add solution skeleton and verify ATAS plugin loading

Two-assembly layout: StopHunt.Core holds the domain logic with no ATAS
references so it can be tested without the platform; StopHunt is the adapter.
A throwaway probe indicator confirms ATAS resolves both assemblies at runtime.

Also records the real ATAS API signatures in docs/atas-api-notes.md, so the
adapter is written against verified members rather than assumed ones."
```

---

### Task 2: Kern-Datentypen und Test-Helfer

**Files:**
- Delete: `src/StopHunt.Core/Probe.cs`
- Create: `src/StopHunt.Core/PriceLevel.cs`
- Create: `src/StopHunt.Core/Bar.cs`
- Create: `src/StopHunt.Core/Enums.cs`
- Create: `src/StopHunt.Core/LiquidityPool.cs`
- Create: `tests/StopHunt.Core.Tests/BarBuilder.cs`
- Create: `tests/StopHunt.Core.Tests/BarBuilderTests.cs`
- Modify: `src/StopHunt/ProbeIndicator.cs` (Referenz auf `Probe.Marker` durch Literal ersetzen)

**Interfaces:**
- Consumes: nichts
- Produces: `Bar`, `PriceLevel`, `LiquidityPool`, `PoolSide`, `PoolType`, `PoolState`, `SweepState` und `BarBuilder`. Alle folgenden Tasks bauen darauf auf.

- [ ] **Step 1: Enums schreiben**

`src/StopHunt.Core/Enums.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>Which side of the book the resting stops sit on.</summary>
public enum PoolSide
{
    /// <summary>Above highs. Buy stops (shorts' stops) and breakout buy orders.</summary>
    BuySide,

    /// <summary>Below lows. Sell stops (longs' stops).</summary>
    SellSide
}

/// <summary>Pool origin. Drives the type base weight in the strength formula.</summary>
public enum PoolType
{
    SingleSwing,
    EqualHighLow,
    OvernightHighLow,
    InitialBalance,
    RthHighLow,
    PrevDayHighLow,
    PrevDayClose,
    PrevWeekHighLow
}

public enum PoolState
{
    Active,

    /// <summary>Price traded through the level. The liquidity is gone regardless of
    /// whether a reclaim followed — that only decides the label, not the consumption.</summary>
    Consumed
}

public enum SweepState
{
    Idle,
    Armed,
    Confirmed,
    Expired
}
```

- [ ] **Step 2: `PriceLevel` und `Bar` schreiben**

`src/StopHunt.Core/PriceLevel.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>One footprint cell: the volume traded at a single price within one bar.</summary>
public sealed record PriceLevel(decimal Price, decimal BidVolume, decimal AskVolume)
{
    public decimal Volume => BidVolume + AskVolume;

    /// <summary>Aggressive buying minus aggressive selling.</summary>
    public decimal Delta => AskVolume - BidVolume;
}
```

`src/StopHunt.Core/Bar.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// The adapter boundary. Everything in StopHunt.Core consumes bars in this shape,
/// so the domain logic never sees an ATAS type and stays testable without the platform.
/// </summary>
/// <param name="Levels">Footprint cells, ascending by price. Empty when the feed has no
/// footprint for this bar — the scorer degrades to geometry in that case.</param>
public sealed record Bar(
    int Index,
    DateTime OpenTimeUtc,
    DateTime CloseTimeUtc,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    IReadOnlyList<PriceLevel> Levels)
{
    public bool HasFootprint => Levels.Count > 0;
}
```

- [ ] **Step 3: `LiquidityPool` schreiben**

Bewusst eine veränderliche Klasse, kein Record: Berührungszahl, Prominenz und Zustand ändern sich über die Lebensdauer, und Registry wie Detektor teilen sich dieselbe Referenz.

`src/StopHunt.Core/LiquidityPool.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>A price level with suspected stop concentration.</summary>
public sealed class LiquidityPool
{
    public required int Id { get; init; }
    public required PoolSide Side { get; init; }
    public required int CreatedBarIndex { get; init; }
    public required DateTime CreatedTimeUtc { get; init; }

    /// <summary>The level itself. For merged clusters this is the outermost extreme,
    /// not the mean — that is where the stops actually rest.</summary>
    public required decimal Price { get; set; }

    public required PoolType Type { get; set; }

    /// <summary>Rejected touches, including the one that formed the pool. Starts at 1.</summary>
    public int TouchCount { get; set; } = 1;

    /// <summary>Furthest distance in ticks price has travelled away from this level since it formed.</summary>
    public decimal MaxProminenceTicks { get; set; }

    public PoolState State { get; set; } = PoolState.Active;

    /// <summary>Bar at which price penetrated the level. -1 while still active.</summary>
    public int ConsumedBarIndex { get; set; } = -1;

    /// <summary>Cached strength 0-10, refreshed by PoolRegistry each bar.</summary>
    public decimal Strength { get; set; }

    public bool IsActive => State == PoolState.Active;
}
```

- [ ] **Step 4: `BarBuilder` schreiben**

Der Test-Helfer, auf dem alle weiteren Tests aufbauen. Er muss angenehm zu lesen sein, sonst werden die Tests unleserlich.

`tests/StopHunt.Core.Tests/BarBuilder.cs`:

```csharp
using StopHunt.Core;

namespace StopHunt.Core.Tests;

/// <summary>Builds synthetic bar sequences for tests. Times advance by one minute per bar
/// unless overridden, which keeps second-based window assertions easy to reason about.</summary>
public sealed class BarBuilder
{
    private readonly List<Bar> _bars = [];
    private DateTime _clock = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
    private TimeSpan _barLength = TimeSpan.FromMinutes(1);

    public static BarBuilder Create() => new();

    public BarBuilder StartingAt(DateTime utc) { _clock = utc; return this; }

    public BarBuilder WithBarLength(TimeSpan length) { _barLength = length; return this; }

    /// <summary>Adds a bar. Open and close default to the midpoint of the range.</summary>
    public BarBuilder Bar(decimal high, decimal low, decimal? open = null, decimal? close = null,
                          decimal volume = 100m, IReadOnlyList<PriceLevel>? levels = null)
    {
        var mid = (high + low) / 2m;
        var bar = new Bar(
            Index: _bars.Count,
            OpenTimeUtc: _clock,
            CloseTimeUtc: _clock + _barLength,
            Open: open ?? mid,
            High: high,
            Low: low,
            Close: close ?? mid,
            Volume: volume,
            Levels: levels ?? []);

        _bars.Add(bar);
        _clock += _barLength;
        return this;
    }

    /// <summary>Adds <paramref name="count"/> flat bars at the given level. Useful padding
    /// around swing points so the fractal window has room.</summary>
    public BarBuilder Flat(int count, decimal high, decimal low)
    {
        for (var i = 0; i < count; i++) Bar(high, low);
        return this;
    }

    /// <summary>Attaches a footprint to the most recently added bar.</summary>
    public BarBuilder WithLevels(params (decimal Price, decimal Bid, decimal Ask)[] cells)
    {
        if (_bars.Count == 0)
            throw new InvalidOperationException("Add a bar before attaching levels.");

        var levels = cells
            .OrderBy(c => c.Price)
            .Select(c => new PriceLevel(c.Price, c.Bid, c.Ask))
            .ToList();

        var last = _bars[^1];
        _bars[^1] = last with { Levels = levels, Volume = levels.Sum(l => l.Volume) };
        return this;
    }

    public IReadOnlyList<Bar> Build() => _bars;
}
```

- [ ] **Step 5: Failing tests für den BarBuilder schreiben**

`tests/StopHunt.Core.Tests/BarBuilderTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class BarBuilderTests
{
    [Fact]
    public void AssignsSequentialIndices()
    {
        var bars = BarBuilder.Create().Bar(10m, 9m).Bar(11m, 10m).Bar(12m, 11m).Build();

        Assert.Equal([0, 1, 2], bars.Select(b => b.Index));
    }

    [Fact]
    public void AdvancesClockByBarLength()
    {
        var bars = BarBuilder.Create()
            .StartingAt(new DateTime(2026, 1, 5, 14, 0, 0, DateTimeKind.Utc))
            .WithBarLength(TimeSpan.FromMinutes(5))
            .Bar(10m, 9m)
            .Bar(11m, 10m)
            .Build();

        Assert.Equal(new DateTime(2026, 1, 5, 14, 0, 0, DateTimeKind.Utc), bars[0].OpenTimeUtc);
        Assert.Equal(new DateTime(2026, 1, 5, 14, 5, 0, DateTimeKind.Utc), bars[1].OpenTimeUtc);
        Assert.Equal(new DateTime(2026, 1, 5, 14, 10, 0, DateTimeKind.Utc), bars[1].CloseTimeUtc);
    }

    [Fact]
    public void DefaultsOpenAndCloseToRangeMidpoint()
    {
        var bar = BarBuilder.Create().Bar(high: 12m, low: 10m).Build()[0];

        Assert.Equal(11m, bar.Open);
        Assert.Equal(11m, bar.Close);
    }

    [Fact]
    public void BarsWithoutLevelsReportNoFootprint()
    {
        var bar = BarBuilder.Create().Bar(10m, 9m).Build()[0];

        Assert.False(bar.HasFootprint);
        Assert.Empty(bar.Levels);
    }

    [Fact]
    public void WithLevelsSortsByPriceAndRecomputesVolume()
    {
        var bar = BarBuilder.Create()
            .Bar(12m, 10m)
            .WithLevels((12m, 5m, 20m), (10m, 30m, 4m), (11m, 8m, 8m))
            .Build()[0];

        Assert.True(bar.HasFootprint);
        Assert.Equal([10m, 11m, 12m], bar.Levels.Select(l => l.Price));
        Assert.Equal(75m, bar.Volume);
    }

    [Fact]
    public void PriceLevelComputesVolumeAndDelta()
    {
        var level = new PriceLevel(100m, BidVolume: 30m, AskVolume: 50m);

        Assert.Equal(80m, level.Volume);
        Assert.Equal(20m, level.Delta);
    }

    [Fact]
    public void WithLevelsBeforeAnyBarThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => BarBuilder.Create().WithLevels((10m, 1m, 1m)));
    }

    [Fact]
    public void FlatAddsRequestedNumberOfBars()
    {
        var bars = BarBuilder.Create().Flat(4, 10m, 9m).Build();

        Assert.Equal(4, bars.Count);
        Assert.All(bars, b => Assert.Equal(10m, b.High));
    }
}
```

- [ ] **Step 6: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests`
Expected: FAIL — `Probe.cs` ist noch da, aber `BarBuilder` und die Typen fehlen bzw. sind gerade erst geschrieben. Falls schon alles kompiliert, hier trotzdem laufen lassen: der Zweck ist zu sehen, dass die Tests wirklich ausgeführt werden.

- [ ] **Step 7: `Probe.cs` entfernen und den Probe-Indikator entkoppeln**

`src/StopHunt.Core/Probe.cs` löschen. In `src/StopHunt/ProbeIndicator.cs` die Zeile

```csharp
context.DrawString(Probe.Marker, ...
```

ersetzen durch

```csharp
context.DrawString("StopHunt loaded", ...
```

und das `using StopHunt.Core;` entfernen, falls sonst nicht mehr gebraucht.

- [ ] **Step 8: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests`
Expected: PASS, 8 Tests.

- [ ] **Step 9: Commit**

```bash
git add -A
git commit -m "Add core value types and the synthetic bar builder

Bar and PriceLevel form the adapter boundary: the domain logic consumes bars in
this shape and never sees an ATAS type. LiquidityPool is deliberately mutable
since touch count, prominence and state change over its lifetime and the
detector and registry share the reference.

BarBuilder is the foundation every later test rests on, so it is tested itself."
```

---

### Task 3: `StopHuntSettings`

Der Parameter-Container. Jede Zahl aus der Spec lebt hier — der ATAS-Dialog in Task 12 bindet nur noch daran. Reines POCO, kein ATAS-Bezug.

**Files:**
- Create: `src/StopHunt.Core/StopHuntSettings.cs`
- Create: `tests/StopHunt.Core.Tests/StopHuntSettingsTests.cs`

**Interfaces:**
- Consumes: `PoolType` aus Task 2
- Produces: `StopHuntSettings` mit allen Properties unten. Jede folgende Klasse bekommt eine Instanz im Konstruktor. `TickSize` wird zur Laufzeit vom Indikator aus `InstrumentInfo` gesetzt.

- [ ] **Step 1: Failing test schreiben**

`tests/StopHunt.Core.Tests/StopHuntSettingsTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class StopHuntSettingsTests
{
    [Fact]
    public void DefaultsAreCalibratedForNq()
    {
        var s = new StopHuntSettings();

        Assert.Equal(0.25m, s.TickSize);
        Assert.Equal(8, s.EqualLevelToleranceTicks);
        Assert.Equal(12, s.MergeToleranceTicks);
        Assert.Equal(10, s.ReclaimBufferTicks);
        Assert.Equal(2, s.MinPenetrationTicks);
        Assert.Equal(160, s.ProminenceRefTicks);
        Assert.Equal(300, s.ReturnWindowSeconds);
        Assert.Equal(0, s.MaxReturnBars);
    }

    [Fact]
    public void ScoreWeightsSumToOne()
    {
        var s = new StopHuntSettings();

        Assert.Equal(1.0, s.WeightDeltaDivergence + s.WeightAbsorption + s.WeightVolumeSpike
                          + s.WeightFailedImbalances + s.WeightReclaimSpeed, precision: 6);
    }

    [Fact]
    public void TypeWeightLookupCoversEveryPoolType()
    {
        var s = new StopHuntSettings();

        foreach (var type in Enum.GetValues<PoolType>())
            Assert.True(s.GetTypeWeight(type) > 0m, $"{type} has no weight");
    }

    [Fact]
    public void TypeWeightsRankEqualHighsHighestAndSingleSwingLowest()
    {
        var s = new StopHuntSettings();

        Assert.Equal(7.0m, s.GetTypeWeight(PoolType.EqualHighLow));
        Assert.Equal(3.0m, s.GetTypeWeight(PoolType.SingleSwing));
        Assert.True(s.GetTypeWeight(PoolType.EqualHighLow) > s.GetTypeWeight(PoolType.OvernightHighLow));
        Assert.True(s.GetTypeWeight(PoolType.OvernightHighLow) > s.GetTypeWeight(PoolType.SingleSwing));
    }

    [Fact]
    public void TicksToPriceUsesTickSize()
    {
        var s = new StopHuntSettings { TickSize = 0.25m };

        Assert.Equal(2.00m, s.TicksToPrice(8));
        Assert.Equal(2.50m, s.TicksToPrice(10));
    }

    [Fact]
    public void PriceToTicksIsTheInverse()
    {
        var s = new StopHuntSettings { TickSize = 0.25m };

        Assert.Equal(8m, s.PriceToTicks(2.00m));
        Assert.Equal(40m, s.PriceToTicks(10.00m));
    }

    [Fact]
    public void PriceToTicksReturnsZeroWhenTickSizeIsZero()
    {
        // Guards against a feed that reports no tick size: better a flat zero than a divide-by-zero.
        var s = new StopHuntSettings { TickSize = 0m };

        Assert.Equal(0m, s.PriceToTicks(5m));
    }
}
```

- [ ] **Step 2: Test laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter StopHuntSettingsTests`
Expected: FAIL — `StopHuntSettings` existiert nicht.

- [ ] **Step 3: `StopHuntSettings` schreiben**

`src/StopHunt.Core/StopHuntSettings.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// Every tunable number in the indicator. The ATAS settings dialog binds to this
/// and nothing else — a value that only exists in code is a bug, because the whole
/// point is calibrating against live charts without recompiling.
/// Tick defaults are calibrated for NQ (tick size 0.25).
/// </summary>
public sealed class StopHuntSettings
{
    // ---- Instrument (set at runtime from InstrumentInfo, not user-editable) ----

    public decimal TickSize { get; set; } = 0.25m;

    // ---- Modules ----

    public bool EnableSwingPools { get; set; } = true;
    public bool EnableSessionPools { get; set; } = true;
    public bool EnableReferenceLevels { get; set; } = true;

    // ---- Pools ----

    public int SwingStrength { get; set; } = 2;
    public int EqualLevelToleranceTicks { get; set; } = 8;
    public int MergeToleranceTicks { get; set; } = 12;
    public int MaxPoolAgeBars { get; set; } = 500;
    public int AgeRefBars { get; set; } = 200;
    public int ProminenceRefTicks { get; set; } = 160;
    public decimal TouchBonus { get; set; } = 0.20m;
    public decimal MaxTouchFactor { get; set; } = 1.6m;

    // ---- Pool type weights ----

    public decimal WeightEqualHighLow { get; set; } = 7.0m;
    public decimal WeightPrevWeekHighLow { get; set; } = 6.0m;
    public decimal WeightOvernightHighLow { get; set; } = 5.5m;
    public decimal WeightPrevDayHighLow { get; set; } = 5.0m;
    public decimal WeightRthHighLow { get; set; } = 5.0m;
    public decimal WeightInitialBalance { get; set; } = 4.5m;
    public decimal WeightPrevDayClose { get; set; } = 3.5m;
    public decimal WeightSingleSwing { get; set; } = 3.0m;

    // ---- Sessions (exchange time, CT) ----

    public TimeSpan OvernightStart { get; set; } = new(17, 0, 0);
    public TimeSpan OvernightEnd { get; set; } = new(8, 30, 0);
    public TimeSpan RthStart { get; set; } = new(8, 30, 0);
    public TimeSpan RthEnd { get; set; } = new(15, 0, 0);
    public int InitialBalanceMinutes { get; set; } = 60;

    /// <summary>Escape hatch when the feed's timestamps do not line up with exchange time.
    /// US and EU daylight saving switch on different dates, so this is not hypothetical.</summary>
    public int SessionTimeZoneOffsetMinutes { get; set; }

    public bool UseFullSessionReferenceLevels { get; set; }

    // ---- Sweep ----

    public int MinPenetrationTicks { get; set; } = 2;
    public int ReclaimBufferTicks { get; set; } = 10;
    public int ReturnWindowSeconds { get; set; } = 300;

    /// <summary>Optional bar cap on top of the seconds window. 0 disables it.</summary>
    public int MaxReturnBars { get; set; }

    // ---- Score ----

    public double WeightDeltaDivergence { get; set; } = 0.35;
    public double WeightAbsorption { get; set; } = 0.25;
    public double WeightVolumeSpike { get; set; } = 0.20;
    public double WeightFailedImbalances { get; set; } = 0.10;
    public double WeightReclaimSpeed { get; set; } = 0.10;

    public double DeltaRefRatio { get; set; } = 0.30;
    public double AbsorptionRefRatio { get; set; } = 3.0;
    public int AbsorptionNeighbourCells { get; set; } = 3;
    public double VolumeSpikeRefRatio { get; set; } = 2.5;
    public int VolumeAvgPeriod { get; set; } = 20;
    public double ImbalanceRatio { get; set; } = 3.0;
    public int FailedImbalanceRef { get; set; } = 3;
    public double ReclaimSpeedRef { get; set; } = 8.0;

    /// <summary>Display filter only. Events below this are still recorded, just not drawn.</summary>
    public double MinScore { get; set; }

    // ---- Display ----

    public bool ShowPoolLines { get; set; } = true;
    public bool ShowSweepZones { get; set; } = true;
    public bool ShowMarkers { get; set; } = true;
    public bool ShowArmedMarkers { get; set; } = true;
    public bool ShowScoreLabel { get; set; } = true;
    public int ConsumedPoolVisibleBars { get; set; } = 30;
    public int PoolLineMinWidth { get; set; } = 1;
    public int PoolLineMaxWidth { get; set; } = 3;

    // ---- Helpers ----

    public decimal GetTypeWeight(PoolType type) => type switch
    {
        PoolType.EqualHighLow     => WeightEqualHighLow,
        PoolType.PrevWeekHighLow  => WeightPrevWeekHighLow,
        PoolType.OvernightHighLow => WeightOvernightHighLow,
        PoolType.PrevDayHighLow   => WeightPrevDayHighLow,
        PoolType.RthHighLow       => WeightRthHighLow,
        PoolType.InitialBalance   => WeightInitialBalance,
        PoolType.PrevDayClose     => WeightPrevDayClose,
        PoolType.SingleSwing      => WeightSingleSwing,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unmapped pool type")
    };

    public decimal TicksToPrice(int ticks) => ticks * TickSize;

    public decimal PriceToTicks(decimal price) => TickSize == 0m ? 0m : price / TickSize;
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter StopHuntSettingsTests`
Expected: PASS, 7 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add StopHuntSettings with NQ-calibrated defaults

Single container for every tunable number. The ATAS dialog will bind to this and
nothing else, so calibrating against live charts never requires a recompile.

GetTypeWeight throws on an unmapped pool type rather than returning a default:
adding a PoolType without a weight is a bug that should surface immediately, not
silently score as zero."
```

---

### Task 4: Pool-Stärke

**Files:**
- Create: `src/StopHunt.Core/PoolStrengthCalculator.cs`
- Create: `tests/StopHunt.Core.Tests/PoolStrengthCalculatorTests.cs`

**Interfaces:**
- Consumes: `LiquidityPool`, `StopHuntSettings`
- Produces: `PoolStrengthCalculator.Calculate(LiquidityPool pool, int currentBarIndex, StopHuntSettings settings) → decimal` (0–10). Wird von `PoolRegistry` in Task 6 pro Bar aufgerufen.

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/PoolStrengthCalculatorTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class PoolStrengthCalculatorTests
{
    private static readonly StopHuntSettings Settings = new();

    private static LiquidityPool Pool(
        PoolType type = PoolType.SingleSwing,
        int touches = 1,
        decimal prominenceTicks = 0m,
        int createdBar = 0) => new()
    {
        Id = 1,
        Side = PoolSide.BuySide,
        Price = 20000m,
        Type = type,
        CreatedBarIndex = createdBar,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc),
        TouchCount = touches,
        MaxProminenceTicks = prominenceTicks
    };

    [Fact]
    public void BareSwingWithNoModifiersScoresItsTypeWeightTimesTheFloor()
    {
        // 3.0 (SingleSwing) x 1.0 (one touch) x 0.85 (no prominence) x 0.90 (no age) = 2.295 -> 2
        var strength = PoolStrengthCalculator.Calculate(Pool(), currentBarIndex: 0, Settings);

        Assert.Equal(2m, strength);
    }

    [Fact]
    public void EqualHighsOutrankSingleSwingsAtEqualConditions()
    {
        var swing = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing), 0, Settings);
        var equal = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow), 0, Settings);

        Assert.True(equal > swing);
    }

    [Fact]
    public void EachAdditionalTouchRaisesStrength()
    {
        var one = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 1), 0, Settings);
        var two = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 2), 0, Settings);
        var four = PoolStrengthCalculator.Calculate(Pool(PoolType.EqualHighLow, touches: 4), 0, Settings);

        Assert.True(two > one);
        Assert.True(four > two);
    }

    [Fact]
    public void TouchFactorIsCappedSoOneLevelCannotRunAway()
    {
        // MaxTouchFactor 1.6 is reached at 4 touches (1 + 0.20 * 3). Further touches add nothing.
        var atCap = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing, touches: 4), 0, Settings);
        var beyond = PoolStrengthCalculator.Calculate(Pool(PoolType.SingleSwing, touches: 30), 0, Settings);

        Assert.Equal(atCap, beyond);
    }

    [Fact]
    public void ProminenceFactorPlateausAtTheReferenceDistance()
    {
        var atRef = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, prominenceTicks: Settings.ProminenceRefTicks), 0, Settings);
        var farBeyond = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, prominenceTicks: Settings.ProminenceRefTicks * 10), 0, Settings);

        Assert.Equal(atRef, farBeyond);
    }

    [Fact]
    public void AgeFactorPlateausAtAgeRefBars()
    {
        var atRef = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: Settings.AgeRefBars, Settings);
        var older = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: Settings.AgeRefBars * 5, Settings);

        Assert.Equal(atRef, older);
    }

    [Fact]
    public void StrongestPossiblePoolClampsAtTen()
    {
        // 7.0 x 1.6 x 1.15 x 1.00 = 12.88, deliberately clamped: a heavily touched,
        // prominent equal high should score the maximum.
        var strength = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, touches: 10, prominenceTicks: 1000m, createdBar: 0),
            currentBarIndex: 1000,
            Settings);

        Assert.Equal(10m, strength);
    }

    [Fact]
    public void StrengthNeverGoesNegative()
    {
        var settings = new StopHuntSettings { WeightSingleSwing = 0m };

        var strength = PoolStrengthCalculator.Calculate(Pool(), 0, settings);

        Assert.Equal(0m, strength);
    }

    [Fact]
    public void NegativeAgeIsTreatedAsZero()
    {
        // Defensive: a pool should never be older than the current bar, but a bad
        // caller must not produce a negative age factor.
        var strength = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 100), currentBarIndex: 0, Settings);

        var atZeroAge = PoolStrengthCalculator.Calculate(
            Pool(PoolType.EqualHighLow, createdBar: 0), currentBarIndex: 0, Settings);

        Assert.Equal(atZeroAge, strength);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter PoolStrengthCalculatorTests`
Expected: FAIL — `PoolStrengthCalculator` existiert nicht.

- [ ] **Step 3: `PoolStrengthCalculator` schreiben**

`src/StopHunt.Core/PoolStrengthCalculator.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// Turns a pool's type, touch history, prominence and age into a 0-10 strength.
/// Multiplicative rather than additive so that a weak type cannot be dragged up
/// to a strong one by modifiers alone — the type sets the ceiling, the modifiers
/// move it within a narrow band.
/// </summary>
public static class PoolStrengthCalculator
{
    public static decimal Calculate(LiquidityPool pool, int currentBarIndex, StopHuntSettings settings)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(settings);

        var typeWeight = settings.GetTypeWeight(pool.Type);

        var raw = typeWeight
                  * TouchFactor(pool, settings)
                  * ProminenceFactor(pool, settings)
                  * AgeFactor(pool, currentBarIndex, settings);

        return Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), 0m, 10m);
    }

    /// <summary>Each rejected touch leaves fresh stops behind and attracts breakout orders.
    /// Capped so one repeatedly probed level cannot dominate the chart.</summary>
    private static decimal TouchFactor(LiquidityPool pool, StopHuntSettings settings)
    {
        var extraTouches = Math.Max(0, pool.TouchCount - 1);
        var factor = 1m + settings.TouchBonus * extraTouches;
        return Math.Min(factor, settings.MaxTouchFactor);
    }

    /// <summary>A level the market has travelled far away from is a more visible reference
    /// than one buried in congestion. Range 0.85-1.15.</summary>
    private static decimal ProminenceFactor(LiquidityPool pool, StopHuntSettings settings)
    {
        if (settings.ProminenceRefTicks <= 0)
            return 1.15m;

        var ratio = Math.Min(pool.MaxProminenceTicks / settings.ProminenceRefTicks, 1m);
        return 0.85m + 0.30m * Math.Max(ratio, 0m);
    }

    /// <summary>Grows to a plateau: older levels have accumulated more stops, but the
    /// effect saturates. Range 0.90-1.00.</summary>
    private static decimal AgeFactor(LiquidityPool pool, int currentBarIndex, StopHuntSettings settings)
    {
        if (settings.AgeRefBars <= 0)
            return 1.00m;

        var ageBars = Math.Max(0, currentBarIndex - pool.CreatedBarIndex);
        var ratio = Math.Min((decimal)ageBars / settings.AgeRefBars, 1m);
        return 0.90m + 0.10m * ratio;
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter PoolStrengthCalculatorTests`
Expected: PASS, 9 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add pool strength calculation

Multiplicative rather than additive: the type weight sets the ceiling and the
modifiers only move it within a narrow band, so a single swing can never be
dressed up as an equal high.

Clamping at 10 is intentional, not a rounding artefact - a heavily touched,
prominent equal high should score the maximum."
```

---

### Task 5: `SwingPoolDetector`

Der Hauptlieferant für Pools. Zwei Schritte in einer Klasse: Fraktale finden, und Fraktale gleicher Höhe zu Equal-High/Low-Pools zusammenfassen.

**Wichtige Unterscheidung:** `EqualLevelToleranceTicks` (8) ist eine *semantische* Verschmelzung — sie macht aus zwei Swings einen stärkeren Pool-Typ. `MergeToleranceTicks` (12) in Task 6 ist reines Entrümpeln der Anzeige über alle Pool-Typen hinweg. Zwei Parameter, zwei Zwecke.

**Files:**
- Create: `src/StopHunt.Core/Detectors/SwingPoolDetector.cs`
- Create: `tests/StopHunt.Core.Tests/Detectors/SwingPoolDetectorTests.cs`

**Interfaces:**
- Consumes: `Bar`, `LiquidityPool`, `PoolSide`, `PoolType`, `StopHuntSettings`
- Produces:
  - `SwingPoolDetector(StopHuntSettings settings, Func<int> idGenerator)`
  - `IReadOnlyList<LiquidityPool> OnBar(IReadOnlyList<Bar> bars, int barIndex)` — liefert die in diesem Bar **neu entstandenen** Pools. Bestehende Pools, die durch ein neues Cluster-Mitglied stärker werden, mutiert der Detektor über die geteilte Referenz und meldet sie nicht erneut.
  - `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/Detectors/SwingPoolDetectorTests.cs`:

```csharp
using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class SwingPoolDetectorTests
{
    private static (SwingPoolDetector Detector, List<LiquidityPool> Pools) Run(
        IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        var nextId = 0;
        var detector = new SwingPoolDetector(settings, () => nextId++);
        var pools = new List<LiquidityPool>();

        for (var i = 0; i < bars.Count; i++)
            pools.AddRange(detector.OnBar(bars, i));

        return (detector, pools);
    }

    [Fact]
    public void DetectsASwingHighOnceTheRightHandBarsConfirmIt()
    {
        // Peak at index 2, two bars of padding either side (SwingStrength = 2).
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // the peak
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var high = Assert.Single(pools, p => p.Side == PoolSide.BuySide);
        Assert.Equal(20m, high.Price);
        Assert.Equal(PoolType.SingleSwing, high.Type);
        Assert.Equal(2, high.CreatedBarIndex);
    }

    [Fact]
    public void DetectsASwingLow()
    {
        var bars = BarBuilder.Create()
            .Bar(20m, 19m).Bar(19m, 18m)
            .Bar(11m, 10m)                 // the trough
            .Bar(19m, 18m).Bar(20m, 19m)
            .Build();

        var (_, pools) = Run(bars);

        var low = Assert.Single(pools, p => p.Side == PoolSide.SellSide);
        Assert.Equal(10m, low.Price);
        Assert.Equal(2, low.CreatedBarIndex);
    }

    [Fact]
    public void DoesNotEmitASwingBeforeTheRightHandWindowIsComplete()
    {
        // Peak at index 2 but only one bar to its right: not yet confirmable.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Empty(pools);
    }

    [Fact]
    public void PlateauIsNotASwingBecauseTheComparisonIsStrict()
    {
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m).Bar(20m, 19m)   // equal highs side by side
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Empty(pools.Where(p => p.Side == PoolSide.BuySide));
    }

    [Fact]
    public void TwoSwingHighsWithinToleranceBecomeOneEqualHighPool()
    {
        // Tolerance 8 ticks x 0.25 = 2.00 points. The two peaks differ by 1.00.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // peak 1
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(21m, 20m)                 // peak 2, 1.00 above peak 1
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var buySide = pools.Where(p => p.Side == PoolSide.BuySide).ToList();
        Assert.Single(buySide);
        Assert.Equal(PoolType.EqualHighLow, buySide[0].Type);
        Assert.Equal(2, buySide[0].TouchCount);
    }

    [Fact]
    public void AnEqualHighClusterSitsAtTheOutermostExtremeNotTheMean()
    {
        // The stops rest above the highest high, not at the average of the cluster.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(21m, 20m)
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(21m, pools.Single(p => p.Side == PoolSide.BuySide).Price);
    }

    [Fact]
    public void AnEqualLowClusterSitsAtTheLowestLow()
    {
        var bars = BarBuilder.Create()
            .Bar(20m, 19m).Bar(19m, 18m)
            .Bar(11m, 10m)
            .Bar(19m, 18m).Bar(19m, 18m)
            .Bar(10m, 9m)
            .Bar(19m, 18m).Bar(20m, 19m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(9m, pools.Single(p => p.Side == PoolSide.SellSide).Price);
    }

    [Fact]
    public void SwingHighsOutsideToleranceStayTwoSeparatePools()
    {
        // 20.00 and 30.00 are far beyond the 2.00 point tolerance.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(30m, 29m)
            .Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var (_, pools) = Run(bars);

        var buySide = pools.Where(p => p.Side == PoolSide.BuySide).ToList();
        Assert.Equal(2, buySide.Count);
        Assert.All(buySide, p => Assert.Equal(PoolType.SingleSwing, p.Type));
    }

    [Fact]
    public void HighsAndLowsAtTheSamePriceNeverCluster()
    {
        // A swing high and a swing low at the same price hold opposite stops, so they
        // must stay separate pools however close they sit.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // 2: swing high at 20
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(30m, 25m).Bar(31m, 26m)   // lift price so a trough can form at 20
            .Bar(28m, 20m)                 // 7: swing low at 20
            .Bar(32m, 25m).Bar(33m, 26m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Equal(20m, pools.Single(p => p.Side == PoolSide.BuySide).Price);
        Assert.Equal(20m, pools.Single(p => p.Side == PoolSide.SellSide).Price);
        Assert.All(pools, p => Assert.Equal(PoolType.SingleSwing, p.Type));
    }

    [Fact]
    public void ResetClearsClusterMemory()
    {
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m).Bar(10m, 9m)
            .Build();

        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SwingPoolDetector(settings, () => nextId++);

        for (var i = 0; i < bars.Count; i++) detector.OnBar(bars, i);
        detector.Reset();

        var afterReset = new List<LiquidityPool>();
        for (var i = 0; i < bars.Count; i++) afterReset.AddRange(detector.OnBar(bars, i));

        // Same input produces the same fresh pool, not a cluster with the pre-reset one.
        Assert.Single(afterReset);
        Assert.Equal(PoolType.SingleSwing, afterReset[0].Type);
    }

    [Fact]
    public void HonoursACustomSwingStrength()
    {
        var settings = new StopHuntSettings { SwingStrength = 1 };
        var bars = BarBuilder.Create()
            .Bar(11m, 10m).Bar(20m, 19m).Bar(11m, 10m)
            .Build();

        var (_, pools) = Run(bars, settings);

        Assert.Single(pools, p => p.Price == 20m);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SwingPoolDetectorTests`
Expected: FAIL — `SwingPoolDetector` existiert nicht.

- [ ] **Step 3: `SwingPoolDetector` schreiben**

`src/StopHunt.Core/Detectors/SwingPoolDetector.cs`:

```csharp
namespace StopHunt.Core.Detectors;

/// <summary>
/// Finds fractal swing points and merges same-side swings that sit at the same height
/// into a single equal-high/low pool.
///
/// A swing is only confirmed once SwingStrength bars have printed to its right. That
/// lag is inherent to the definition, not a repaint: once confirmed the point is final.
/// </summary>
public sealed class SwingPoolDetector
{
    private readonly StopHuntSettings _settings;
    private readonly Func<int> _idGenerator;

    /// <summary>Pools this detector owns, keyed by side. Held by reference so a later
    /// cluster member can strengthen an already-published pool in place.</summary>
    private readonly List<LiquidityPool> _pools = [];

    public SwingPoolDetector(StopHuntSettings settings, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset() => _pools.Clear();

    /// <summary>Processes one bar. Returns only pools newly created by this bar; pools that
    /// merely gained a cluster member are mutated in place and not re-reported.</summary>
    public IReadOnlyList<LiquidityPool> OnBar(IReadOnlyList<Bar> bars, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bars);

        var strength = _settings.SwingStrength;
        if (strength < 1)
            return [];

        // The bar we can confirm now sits SwingStrength bars behind the current one.
        var pivot = barIndex - strength;
        if (pivot - strength < 0)
            return [];

        var created = new List<LiquidityPool>(2);

        if (IsSwingHigh(bars, pivot, strength))
            AddOrCluster(bars, pivot, PoolSide.BuySide, bars[pivot].High, created);

        if (IsSwingLow(bars, pivot, strength))
            AddOrCluster(bars, pivot, PoolSide.SellSide, bars[pivot].Low, created);

        return created;
    }

    private static bool IsSwingHigh(IReadOnlyList<Bar> bars, int pivot, int strength)
    {
        var price = bars[pivot].High;

        for (var offset = 1; offset <= strength; offset++)
        {
            // Strict comparison: a plateau of equal highs is not a swing, because there
            // is no single point the market rejected.
            if (bars[pivot - offset].High >= price) return false;
            if (bars[pivot + offset].High >= price) return false;
        }

        return true;
    }

    private static bool IsSwingLow(IReadOnlyList<Bar> bars, int pivot, int strength)
    {
        var price = bars[pivot].Low;

        for (var offset = 1; offset <= strength; offset++)
        {
            if (bars[pivot - offset].Low <= price) return false;
            if (bars[pivot + offset].Low <= price) return false;
        }

        return true;
    }

    private void AddOrCluster(
        IReadOnlyList<Bar> bars, int pivot, PoolSide side, decimal price, List<LiquidityPool> created)
    {
        var tolerance = _settings.TicksToPrice(_settings.EqualLevelToleranceTicks);
        var existing = _pools.FirstOrDefault(
            p => p.Side == side && p.IsActive && Math.Abs(p.Price - price) <= tolerance);

        if (existing is not null)
        {
            // Equal high/low: same visible level probed twice. Promote and keep the
            // outermost extreme, since that is where the stops sit.
            existing.Type = PoolType.EqualHighLow;
            existing.TouchCount++;
            existing.Price = side == PoolSide.BuySide
                ? Math.Max(existing.Price, price)
                : Math.Min(existing.Price, price);
            return;
        }

        var pool = new LiquidityPool
        {
            Id = _idGenerator(),
            Side = side,
            Price = price,
            Type = PoolType.SingleSwing,
            CreatedBarIndex = pivot,
            CreatedTimeUtc = bars[pivot].OpenTimeUtc
        };

        _pools.Add(pool);
        created.Add(pool);
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SwingPoolDetectorTests`
Expected: PASS, 11 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add swing pool detector with equal high/low clustering

Fractal detection uses a strict comparison, so a plateau of equal highs is not a
swing - there is no single point the market rejected.

Clustered pools take the outermost extreme rather than the mean of their members,
because that is where the stops actually rest. The detector keeps references to
the pools it publishes so a later cluster member strengthens the existing pool in
place instead of creating a duplicate line."
```

---

### Task 6: `PoolRegistry`

Hält die aktiven Pools und pflegt sie über die Zeit: Duplikate verschmelzen, Berührungen zählen, Prominenz fortschreiben, ausaltern, Stärke neu berechnen.

**Files:**
- Create: `src/StopHunt.Core/PoolRegistry.cs`
- Create: `tests/StopHunt.Core.Tests/PoolRegistryTests.cs`

**Interfaces:**
- Consumes: `LiquidityPool`, `Bar`, `StopHuntSettings`, `PoolStrengthCalculator`
- Produces:
  - `PoolRegistry(StopHuntSettings settings)`
  - `void Add(LiquidityPool pool)` — verschmilzt bei Bedarf statt hinzuzufügen
  - `void OnBar(Bar bar, int barIndex)` — Berührungen, Prominenz, Ausaltern, Stärke
  - `void MarkConsumed(LiquidityPool pool, int barIndex)` — vom `SweepTracker` gerufen
  - `IReadOnlyList<LiquidityPool> ActivePools { get; }`
  - `IReadOnlyList<LiquidityPool> AllPools { get; }` — inklusive verbrauchter, noch sichtbarer
  - `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/PoolRegistryTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class PoolRegistryTests
{
    private static LiquidityPool Pool(
        decimal price,
        PoolSide side = PoolSide.BuySide,
        PoolType type = PoolType.SingleSwing,
        int id = 1,
        int createdBar = 0,
        int touches = 1) => new()
    {
        Id = id,
        Side = side,
        Price = price,
        Type = type,
        CreatedBarIndex = createdBar,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc),
        TouchCount = touches
    };

    // ---- Merging ----

    [Fact]
    public void PoolsWithinMergeToleranceCollapseIntoOne()
    {
        // Merge tolerance 12 ticks x 0.25 = 3.00 points.
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1));
        registry.Add(Pool(20002m, id: 2));

        Assert.Single(registry.ActivePools);
    }

    [Fact]
    public void PoolsOutsideMergeToleranceStaySeparate()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1));
        registry.Add(Pool(20010m, id: 2));

        Assert.Equal(2, registry.ActivePools.Count);
    }

    [Fact]
    public void PoolsOnOppositeSidesNeverMerge()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.BuySide, id: 1));
        registry.Add(Pool(20000m, PoolSide.SellSide, id: 2));

        Assert.Equal(2, registry.ActivePools.Count);
    }

    [Fact]
    public void MergedPoolKeepsTheOutermostPriceOnTheBuySide()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.BuySide, id: 1));
        registry.Add(Pool(20002m, PoolSide.BuySide, id: 2));

        Assert.Equal(20002m, registry.ActivePools[0].Price);
    }

    [Fact]
    public void MergedPoolKeepsTheOutermostPriceOnTheSellSide()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, PoolSide.SellSide, id: 1));
        registry.Add(Pool(19998m, PoolSide.SellSide, id: 2));

        Assert.Equal(19998m, registry.ActivePools[0].Price);
    }

    [Fact]
    public void MergedPoolAdoptsTheStrongerType()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, type: PoolType.SingleSwing, id: 1));
        registry.Add(Pool(20001m, type: PoolType.OvernightHighLow, id: 2));

        Assert.Equal(PoolType.OvernightHighLow, registry.ActivePools[0].Type);
    }

    [Fact]
    public void MergedPoolSumsTouchCounts()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1, touches: 2));
        registry.Add(Pool(20001m, id: 2, touches: 3));

        Assert.Equal(5, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void MergeSurvivorIsTheOlderPool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());

        registry.Add(Pool(20000m, id: 1, createdBar: 50));
        registry.Add(Pool(20001m, id: 2, createdBar: 10));

        Assert.Equal(10, registry.ActivePools[0].CreatedBarIndex);
    }

    [Fact]
    public void ConsumedPoolsDoNotAbsorbNewOnes()
    {
        // A fresh swing at a swept level is a new pool with its own touch history,
        // not a revival of the one whose liquidity is already gone.
        var registry = new PoolRegistry(new StopHuntSettings());
        var old = Pool(20000m, id: 1);
        registry.Add(old);
        registry.MarkConsumed(old, barIndex: 5);

        registry.Add(Pool(20001m, id: 2));

        Assert.Single(registry.ActivePools);
        Assert.Equal(2, registry.ActivePools[0].Id);
        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    // ---- Touch counting ----

    [Fact]
    public void ApproachingAndLeavingALevelCountsAsOneTouch()
    {
        var settings = new StopHuntSettings();
        var registry = new PoolRegistry(settings);
        registry.Add(Pool(20000m, PoolSide.BuySide));

        // Approach: high within tolerance (2.00) but below the level.
        registry.OnBar(BarBuilder.Create().Bar(19999m, 19995m).Build()[0], 1);
        // Depart: more than 2 x tolerance (4.00) away.
        registry.OnBar(BarBuilder.Create().Bar(19990m, 19985m).Build()[0], 2);

        Assert.Equal(2, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void SawingAtTheLevelDoesNotInflateTheTouchCount()
    {
        // The hysteresis exists precisely for this: without it, chop at the level
        // would make every pool look heavily defended.
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide));

        for (var i = 1; i <= 10; i++)
            registry.OnBar(BarBuilder.Create().Bar(19999m, 19998m).Build()[0], i);

        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    [Fact]
    public void LeavingWithoutApproachingDoesNotCount()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide));

        registry.OnBar(BarBuilder.Create().Bar(19950m, 19940m).Build()[0], 1);

        Assert.Equal(1, registry.ActivePools[0].TouchCount);
    }

    // ---- Prominence ----

    [Fact]
    public void ProminenceTracksHowFarPriceTravelledAwayFromABuySidePool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide));

        registry.OnBar(BarBuilder.Create().Bar(19990m, 19980m).Build()[0], 1);

        // 20000 - 19980 = 20.00 points = 80 ticks
        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    [Fact]
    public void ProminenceOnlyEverGrows()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.BuySide));

        registry.OnBar(BarBuilder.Create().Bar(19990m, 19980m).Build()[0], 1);
        registry.OnBar(BarBuilder.Create().Bar(19999m, 19998m).Build()[0], 2);

        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    [Fact]
    public void ProminenceTracksUpwardTravelForASellSidePool()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, PoolSide.SellSide));

        registry.OnBar(BarBuilder.Create().Bar(20020m, 20010m).Build()[0], 1);

        Assert.Equal(80m, registry.ActivePools[0].MaxProminenceTicks);
    }

    // ---- Ageing ----

    [Fact]
    public void PoolsOlderThanMaxPoolAgeAreRemoved()
    {
        var settings = new StopHuntSettings { MaxPoolAgeBars = 10 };
        var registry = new PoolRegistry(settings);
        registry.Add(Pool(20000m, createdBar: 0));

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 11);

        Assert.Empty(registry.AllPools);
    }

    [Fact]
    public void ConsumedPoolsStayVisibleForTheConfiguredNumberOfBars()
    {
        var settings = new StopHuntSettings { ConsumedPoolVisibleBars = 5 };
        var registry = new PoolRegistry(settings);
        var pool = Pool(20000m);
        registry.Add(pool);
        registry.MarkConsumed(pool, barIndex: 10);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 14);
        Assert.Single(registry.AllPools);
        Assert.Empty(registry.ActivePools);

        registry.OnBar(BarBuilder.Create().Bar(20000m, 19999m).Build()[0], 16);
        Assert.Empty(registry.AllPools);
    }

    // ---- Strength ----

    [Fact]
    public void StrengthIsRefreshedEachBar()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m, type: PoolType.EqualHighLow));

        Assert.Equal(0m, registry.ActivePools[0].Strength);

        registry.OnBar(BarBuilder.Create().Bar(19900m, 19800m).Build()[0], 1);

        Assert.True(registry.ActivePools[0].Strength > 0m);
    }

    [Fact]
    public void ResetClearsEverything()
    {
        var registry = new PoolRegistry(new StopHuntSettings());
        registry.Add(Pool(20000m));

        registry.Reset();

        Assert.Empty(registry.AllPools);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter PoolRegistryTests`
Expected: FAIL — `PoolRegistry` existiert nicht.

- [ ] **Step 3: `PoolRegistry` schreiben**

`src/StopHunt.Core/PoolRegistry.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// Owns the live set of liquidity pools: deduplicates them, counts rejected touches,
/// tracks how far price has travelled away, ages them out and refreshes their strength.
/// </summary>
public sealed class PoolRegistry
{
    private readonly StopHuntSettings _settings;
    private readonly List<LiquidityPool> _pools = [];

    /// <summary>Pools price is currently sitting near, awaiting a departure to score the touch.
    /// Kept out of LiquidityPool because it is bookkeeping, not pool identity.</summary>
    private readonly HashSet<int> _pendingTouch = [];

    public PoolRegistry(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public IReadOnlyList<LiquidityPool> AllPools => _pools;

    public IReadOnlyList<LiquidityPool> ActivePools => _pools.Where(p => p.IsActive).ToList();

    public void Reset()
    {
        _pools.Clear();
        _pendingTouch.Clear();
    }

    /// <summary>Adds a pool, or folds it into an existing one within merge tolerance.
    /// Merging keeps the chart from filling with bundles of near-identical lines.</summary>
    public void Add(LiquidityPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        var tolerance = _settings.TicksToPrice(_settings.MergeToleranceTicks);

        // Consumed pools are excluded: their liquidity is spent, so a fresh level at the
        // same price is a new pool with its own touch history, not a revival.
        var existing = _pools.FirstOrDefault(
            p => p.IsActive && p.Side == pool.Side && Math.Abs(p.Price - pool.Price) <= tolerance);

        if (existing is null)
        {
            _pools.Add(pool);
            return;
        }

        var survivor = existing.CreatedBarIndex <= pool.CreatedBarIndex ? existing : pool;
        var absorbed = ReferenceEquals(survivor, existing) ? pool : existing;

        survivor.Price = survivor.Side == PoolSide.BuySide
            ? Math.Max(existing.Price, pool.Price)
            : Math.Min(existing.Price, pool.Price);

        if (_settings.GetTypeWeight(absorbed.Type) > _settings.GetTypeWeight(survivor.Type))
            survivor.Type = absorbed.Type;

        survivor.TouchCount = existing.TouchCount + pool.TouchCount;
        survivor.MaxProminenceTicks = Math.Max(existing.MaxProminenceTicks, pool.MaxProminenceTicks);

        if (!ReferenceEquals(survivor, existing))
        {
            _pools.Remove(existing);
            _pools.Add(survivor);
        }
    }

    /// <summary>Called by SweepTracker the moment price trades through the level. The
    /// liquidity is gone at that point regardless of whether a reclaim follows.</summary>
    public void MarkConsumed(LiquidityPool pool, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(pool);

        pool.State = PoolState.Consumed;
        pool.ConsumedBarIndex = barIndex;
        _pendingTouch.Remove(pool.Id);
    }

    public void OnBar(Bar bar, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bar);

        foreach (var pool in _pools.Where(p => p.IsActive))
        {
            UpdateTouches(pool, bar);
            UpdateProminence(pool, bar);
        }

        RemoveStalePools(barIndex);

        foreach (var pool in _pools)
            pool.Strength = PoolStrengthCalculator.Calculate(pool, barIndex, _settings);
    }

    /// <summary>Two-phase so that chop at the level cannot inflate the count: price must
    /// first come within tolerance, then leave by twice that distance, before it scores.</summary>
    private void UpdateTouches(LiquidityPool pool, Bar bar)
    {
        var tolerance = _settings.TicksToPrice(_settings.EqualLevelToleranceTicks);
        var distance = pool.Side == PoolSide.BuySide
            ? pool.Price - bar.High
            : bar.Low - pool.Price;

        if (distance < 0m)
            return;   // penetrated; SweepTracker owns this pool now

        if (distance <= tolerance)
        {
            _pendingTouch.Add(pool.Id);
            return;
        }

        if (distance > tolerance * 2m && _pendingTouch.Remove(pool.Id))
            pool.TouchCount++;
    }

    private void UpdateProminence(LiquidityPool pool, Bar bar)
    {
        var travel = pool.Side == PoolSide.BuySide
            ? pool.Price - bar.Low
            : bar.High - pool.Price;

        if (travel <= 0m)
            return;

        pool.MaxProminenceTicks = Math.Max(pool.MaxProminenceTicks, _settings.PriceToTicks(travel));
    }

    private void RemoveStalePools(int barIndex)
    {
        _pools.RemoveAll(p =>
        {
            if (p.State == PoolState.Consumed && p.ConsumedBarIndex >= 0)
                return barIndex - p.ConsumedBarIndex > _settings.ConsumedPoolVisibleBars;

            return _settings.MaxPoolAgeBars > 0
                   && barIndex - p.CreatedBarIndex > _settings.MaxPoolAgeBars;
        });
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter PoolRegistryTests`
Expected: PASS, 19 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add pool registry with merging, touch counting and ageing

Touch counting is two-phase on purpose: price must come within tolerance and
then leave by twice that distance before it scores. Without the hysteresis,
chop at a level would make every pool look heavily defended.

Consumed pools are excluded from merging, so a fresh swing at a swept level
starts its own touch history rather than inheriting a spent one."
```

---

### Task 7: `SessionClock`

Die Zeitzonen- und Handelstag-Logik. Eigene Klasse, weil sie in Tasks 8 und 9 beide gebraucht wird und weil Sommerzeit-Fehler sonst an zwei Stellen entstehen.

**Files:**
- Create: `src/StopHunt.Core/SessionClock.cs`
- Create: `tests/StopHunt.Core.Tests/SessionClockTests.cs`

**Interfaces:**
- Consumes: `StopHuntSettings`
- Produces:
  - `SessionClock(StopHuntSettings settings)`
  - `DateTime ToExchangeTime(DateTime utc)`
  - `DateOnly TradingDay(DateTime utc)` — der CME-Handelstag, der um 17:00 CT auf den nächsten Kalendertag springt
  - `bool IsInOvernight(DateTime utc)`, `bool IsInRth(DateTime utc)`, `bool IsInInitialBalance(DateTime utc)`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/SessionClockTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class SessionClockTests
{
    private static readonly SessionClock Clock = new(new StopHuntSettings());

    /// <summary>2026-01-15 is firmly inside CST (UTC-6), well away from any DST switch.</summary>
    private static DateTime WinterUtc(int hour, int minute = 0)
        => new(2026, 1, 15, hour, minute, 0, DateTimeKind.Utc);

    /// <summary>2026-07-15 is firmly inside CDT (UTC-5).</summary>
    private static DateTime SummerUtc(int hour, int minute = 0)
        => new(2026, 7, 15, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void ConvertsUtcToCentralStandardTimeInWinter()
    {
        Assert.Equal(new DateTime(2026, 1, 15, 8, 30, 0), Clock.ToExchangeTime(WinterUtc(14, 30)));
    }

    [Fact]
    public void ConvertsUtcToCentralDaylightTimeInSummer()
    {
        // The whole reason session times are configured in exchange time: the UTC offset
        // of the RTH open moves, the exchange-time value does not.
        Assert.Equal(new DateTime(2026, 7, 15, 8, 30, 0), Clock.ToExchangeTime(SummerUtc(13, 30)));
    }

    [Fact]
    public void AppliesTheManualOffsetOnTopOfTheZoneConversion()
    {
        var clock = new SessionClock(new StopHuntSettings { SessionTimeZoneOffsetMinutes = 60 });

        Assert.Equal(new DateTime(2026, 1, 15, 9, 30, 0), clock.ToExchangeTime(WinterUtc(14, 30)));
    }

    [Fact]
    public void RthOpenIsInsideRth()
    {
        Assert.True(Clock.IsInRth(WinterUtc(14, 30)));   // 08:30 CT
    }

    [Fact]
    public void RthCloseIsExclusive()
    {
        Assert.False(Clock.IsInRth(WinterUtc(21, 0)));   // 15:00 CT
    }

    [Fact]
    public void MiddayIsInsideRthButNotInsideOvernight()
    {
        Assert.True(Clock.IsInRth(WinterUtc(18, 0)));    // 12:00 CT
        Assert.False(Clock.IsInOvernight(WinterUtc(18, 0)));
    }

    [Fact]
    public void OvernightSpansMidnight()
    {
        Assert.True(Clock.IsInOvernight(WinterUtc(23, 30)));           // 17:30 CT
        Assert.True(Clock.IsInOvernight(WinterUtc(6, 0)));             // 00:00 CT
        Assert.True(Clock.IsInOvernight(WinterUtc(14, 0)));            // 08:00 CT
    }

    [Fact]
    public void OvernightEndsAtTheRthOpen()
    {
        Assert.False(Clock.IsInOvernight(WinterUtc(14, 30)));          // 08:30 CT
    }

    [Fact]
    public void InitialBalanceCoversTheFirstHourOfRth()
    {
        Assert.True(Clock.IsInInitialBalance(WinterUtc(14, 30)));      // 08:30 CT
        Assert.True(Clock.IsInInitialBalance(WinterUtc(15, 29)));      // 09:29 CT
        Assert.False(Clock.IsInInitialBalance(WinterUtc(15, 30)));     // 09:30 CT
    }

    [Fact]
    public void TradingDayMatchesTheCalendarDayDuringRth()
    {
        Assert.Equal(new DateOnly(2026, 1, 15), Clock.TradingDay(WinterUtc(18, 0)));  // 12:00 CT
    }

    [Fact]
    public void TradingDayRollsForwardAtTheGlobexOpen()
    {
        // 17:00 CT on the 15th already belongs to the 16th's trading day.
        Assert.Equal(new DateOnly(2026, 1, 16), Clock.TradingDay(WinterUtc(23, 0)));
    }

    [Fact]
    public void TradingDayBeforeTheGlobexOpenStillBelongsToTheCurrentDay()
    {
        Assert.Equal(new DateOnly(2026, 1, 15), Clock.TradingDay(WinterUtc(22, 59)));  // 16:59 CT
    }

    [Fact]
    public void EarlyMorningBelongsToTheSameTradingDayAsTheEveningBefore()
    {
        var evening = Clock.TradingDay(new DateTime(2026, 1, 15, 23, 30, 0, DateTimeKind.Utc));
        var morning = Clock.TradingDay(new DateTime(2026, 1, 16, 8, 0, 0, DateTimeKind.Utc));

        Assert.Equal(evening, morning);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SessionClockTests`
Expected: FAIL — `SessionClock` existiert nicht.

- [ ] **Step 3: `SessionClock` schreiben**

`src/StopHunt.Core/SessionClock.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// Converts feed timestamps to exchange time and answers which session a bar belongs to.
///
/// Session boundaries are configured in exchange time rather than local time because
/// US and EU daylight saving switch on different dates: for roughly three weeks each
/// spring and autumn the RTH open moves by an hour when viewed from Europe, but stays
/// put when viewed from Chicago.
/// </summary>
public sealed class SessionClock
{
    private readonly StopHuntSettings _settings;
    private readonly TimeZoneInfo _exchangeZone;

    public SessionClock(StopHuntSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _exchangeZone = ResolveCentralTime();
    }

    private static TimeZoneInfo ResolveCentralTime()
    {
        // .NET accepts IANA ids on Windows, but fall back to the Windows id so a machine
        // without the ICU data still works rather than throwing at construction time.
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time"); }
    }

    public DateTime ToExchangeTime(DateTime utc)
    {
        var ct = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utc, DateTimeKind.Utc), _exchangeZone);

        return ct.AddMinutes(_settings.SessionTimeZoneOffsetMinutes);
    }

    /// <summary>The CME trading day, which begins at the Globex open the previous evening.
    /// A bar at 18:00 CT on Monday belongs to Tuesday's trading day.</summary>
    public DateOnly TradingDay(DateTime utc)
    {
        var ct = ToExchangeTime(utc);
        var date = DateOnly.FromDateTime(ct);

        return ct.TimeOfDay >= _settings.OvernightStart ? date.AddDays(1) : date;
    }

    /// <summary>Globex open through the RTH open. Wraps midnight, so the comparison is a
    /// union rather than a range.</summary>
    public bool IsInOvernight(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        var start = _settings.OvernightStart;
        var end = _settings.OvernightEnd;

        return start > end
            ? time >= start || time < end
            : time >= start && time < end;
    }

    public bool IsInRth(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        return time >= _settings.RthStart && time < _settings.RthEnd;
    }

    public bool IsInInitialBalance(DateTime utc)
    {
        var time = ToExchangeTime(utc).TimeOfDay;
        var end = _settings.RthStart.Add(TimeSpan.FromMinutes(_settings.InitialBalanceMinutes));

        return time >= _settings.RthStart && time < end;
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SessionClockTests`
Expected: PASS, 13 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add session clock for exchange-time boundaries

Session windows are configured in exchange time, not local time: US and EU
daylight saving switch on different dates, so for about three weeks each spring
and autumn the RTH open moves when viewed from Europe but not from Chicago.

TradingDay implements the CME convention where the day rolls at the Globex open,
so an evening bar and the following morning share one trading day."
```

---

### Task 8: `SessionPoolDetector`

ONH/ONL, Initial Balance und RTH-Range. Die zentrale Regel: eine laufende Session hat ein bewegliches Extrem und ist deshalb **noch kein Pool** — sie friert erst mit Session-Ende ein.

**Files:**
- Create: `src/StopHunt.Core/Detectors/SessionPoolDetector.cs`
- Create: `tests/StopHunt.Core.Tests/Detectors/SessionPoolDetectorTests.cs`

**Interfaces:**
- Consumes: `Bar`, `LiquidityPool`, `SessionClock`, `StopHuntSettings`
- Produces:
  - `SessionPoolDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)`
  - `IReadOnlyList<LiquidityPool> OnBar(Bar bar)`
  - `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/Detectors/SessionPoolDetectorTests.cs`:

```csharp
using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class SessionPoolDetectorTests
{
    /// <summary>Globex open on 2026-01-15 (17:00 CT = 23:00 UTC in winter). Everything
    /// from here belongs to the 2026-01-16 trading day.</summary>
    private static readonly DateTime GlobexOpenUtc = new(2026, 1, 15, 23, 0, 0, DateTimeKind.Utc);

    // 30-minute bars from the Globex open. Landmark indices:
    //   0  = 17:00 CT, overnight opens
    //   31 = 08:30 CT, RTH and IB open  -> overnight freezes here
    //   33 = 09:30 CT, IB closes        -> IB freezes here
    //   44 = 15:00 CT, RTH closes       -> RTH freezes here
    private const int OvernightFreezeBar = 31;
    private const int IbFreezeBar = 33;
    private const int RthFreezeBar = 44;

    private static List<Bar> Bars(int count = 46)
    {
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromMinutes(30));

        for (var i = 0; i < count; i++) builder.Bar(20000m, 19990m);
        return builder.Build().ToList();
    }

    private static List<LiquidityPool> RunUpTo(IReadOnlyList<Bar> bars, int lastIndex)
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SessionPoolDetector(settings, new SessionClock(settings), () => nextId++);

        var pools = new List<LiquidityPool>();
        for (var i = 0; i <= lastIndex; i++) pools.AddRange(detector.OnBar(bars[i]));
        return pools;
    }

    [Fact]
    public void ARunningOvernightSessionProducesNoPool()
    {
        // The extreme is still moving, so there is nothing to hunt yet.
        var pools = RunUpTo(Bars(), OvernightFreezeBar - 1);

        Assert.Empty(pools);
    }

    [Fact]
    public void OvernightFreezesIntoTwoPoolsAtTheRthOpen()
    {
        var pools = RunUpTo(Bars(), OvernightFreezeBar);

        var overnight = pools.Where(p => p.Type == PoolType.OvernightHighLow).ToList();
        Assert.Equal(2, overnight.Count);
        Assert.Contains(overnight, p => p.Side == PoolSide.BuySide);
        Assert.Contains(overnight, p => p.Side == PoolSide.SellSide);
    }

    [Fact]
    public void OvernightHighTakesTheHighestHighOfTheSession()
    {
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20050m, onh.Price);
    }

    [Fact]
    public void OvernightLowTakesTheLowestLowOfTheSession()
    {
        var bars = Bars();
        bars[12] = bars[12] with { Low = 19900m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onl = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.SellSide);
        Assert.Equal(19900m, onl.Price);
    }

    [Fact]
    public void ThePoolIsAnchoredToTheBarThatMadeTheExtreme()
    {
        // The line should start where the level was formed, not where the session ended.
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(10, onh.CreatedBarIndex);
    }

    [Fact]
    public void InitialBalanceFreezesAfterTheConfiguredMinutes()
    {
        var beforeClose = RunUpTo(Bars(), IbFreezeBar - 1);
        Assert.DoesNotContain(beforeClose, p => p.Type == PoolType.InitialBalance);

        var afterClose = RunUpTo(Bars(), IbFreezeBar);
        Assert.Equal(2, afterClose.Count(p => p.Type == PoolType.InitialBalance));
    }

    [Fact]
    public void InitialBalanceOnlyCoversItsOwnWindow()
    {
        var bars = Bars();
        bars[31] = bars[31] with { High = 20040m };   // inside the IB window
        bars[40] = bars[40] with { High = 20080m };   // later in RTH, must not count

        var pools = RunUpTo(bars, IbFreezeBar);

        var ibh = pools.Single(p => p.Type == PoolType.InitialBalance && p.Side == PoolSide.BuySide);
        Assert.Equal(20040m, ibh.Price);
    }

    [Fact]
    public void RthFreezesAtTheClose()
    {
        var beforeClose = RunUpTo(Bars(), RthFreezeBar - 1);
        Assert.DoesNotContain(beforeClose, p => p.Type == PoolType.RthHighLow);

        var afterClose = RunUpTo(Bars(), RthFreezeBar);
        Assert.Equal(2, afterClose.Count(p => p.Type == PoolType.RthHighLow));
    }

    [Fact]
    public void RthRangeSpansTheWholeSessionNotJustTheInitialBalance()
    {
        var bars = Bars();
        bars[31] = bars[31] with { High = 20040m };
        bars[40] = bars[40] with { High = 20080m };

        var pools = RunUpTo(bars, RthFreezeBar);

        var rthHigh = pools.Single(p => p.Type == PoolType.RthHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20080m, rthHigh.Price);
    }

    [Fact]
    public void EachSessionFreezesExactlyOnce()
    {
        var pools = RunUpTo(Bars(), 45);

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.OvernightHighLow));
        Assert.Equal(2, pools.Count(p => p.Type == PoolType.InitialBalance));
        Assert.Equal(2, pools.Count(p => p.Type == PoolType.RthHighLow));
    }

    [Fact]
    public void ANewTradingDayStartsFreshAccumulators()
    {
        // 96 half-hour bars covers two Globex opens, so the overnight session runs twice.
        var pools = RunUpTo(Bars(100), 99);

        Assert.Equal(4, pools.Count(p => p.Type == PoolType.OvernightHighLow));
    }

    [Fact]
    public void PoolsCarryTheTimestampOfTheExtremeBar()
    {
        var bars = Bars();
        bars[10] = bars[10] with { High = 20050m };

        var pools = RunUpTo(bars, OvernightFreezeBar);

        var onh = pools.Single(p => p.Type == PoolType.OvernightHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(bars[10].OpenTimeUtc, onh.CreatedTimeUtc);
    }

    [Fact]
    public void ResetDropsPartiallyAccumulatedSessions()
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new SessionPoolDetector(settings, new SessionClock(settings), () => nextId++);
        var bars = Bars();

        for (var i = 0; i < OvernightFreezeBar; i++) detector.OnBar(bars[i]);
        detector.Reset();

        // The overnight accumulator is gone, so the RTH open has nothing to freeze.
        var pools = detector.OnBar(bars[OvernightFreezeBar]);

        Assert.DoesNotContain(pools, p => p.Type == PoolType.OvernightHighLow);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SessionPoolDetectorTests`
Expected: FAIL — `SessionPoolDetector` existiert nicht.

- [ ] **Step 3: `SessionPoolDetector` schreiben**

`src/StopHunt.Core/Detectors/SessionPoolDetector.cs`:

```csharp
namespace StopHunt.Core.Detectors;

/// <summary>
/// Freezes session extremes into pools. Overnight high/low is the important one for
/// index futures: those are the stops the cash open typically reaches for.
///
/// A running session is deliberately not a pool. Its extreme still moves, so arming a
/// sweep against it would mean tracking a level that walks away from the tracker.
/// </summary>
public sealed class SessionPoolDetector
{
    private readonly StopHuntSettings _settings;
    private readonly SessionClock _clock;
    private readonly Func<int> _idGenerator;

    private readonly SessionRange _overnight = new();
    private readonly SessionRange _initialBalance = new();
    private readonly SessionRange _rth = new();

    private DateOnly? _tradingDay;

    public SessionPoolDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset()
    {
        _overnight.Clear();
        _initialBalance.Clear();
        _rth.Clear();
        _tradingDay = null;
    }

    public IReadOnlyList<LiquidityPool> OnBar(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        var created = new List<LiquidityPool>(2);
        var day = _clock.TradingDay(bar.OpenTimeUtc);

        if (_tradingDay is not null && day != _tradingDay)
        {
            // A gap in the data can skip past a session close, so flush before rolling over.
            Freeze(_overnight, PoolType.OvernightHighLow, created);
            Freeze(_initialBalance, PoolType.InitialBalance, created);
            Freeze(_rth, PoolType.RthHighLow, created);
        }

        _tradingDay = day;

        Accumulate(_overnight, PoolType.OvernightHighLow, _clock.IsInOvernight(bar.OpenTimeUtc), bar, created);
        Accumulate(_initialBalance, PoolType.InitialBalance, _clock.IsInInitialBalance(bar.OpenTimeUtc), bar, created);
        Accumulate(_rth, PoolType.RthHighLow, _clock.IsInRth(bar.OpenTimeUtc), bar, created);

        return created;
    }

    private void Accumulate(
        SessionRange range, PoolType type, bool inSession, Bar bar, List<LiquidityPool> created)
    {
        if (inSession)
        {
            range.Add(bar);
            return;
        }

        // First bar outside the window: the session just closed and its extremes are final.
        Freeze(range, type, created);
    }

    private void Freeze(SessionRange range, PoolType type, List<LiquidityPool> created)
    {
        if (!range.HasData)
            return;

        created.Add(MakePool(type, PoolSide.BuySide, range.High, range.HighBarIndex, range.HighTimeUtc));
        created.Add(MakePool(type, PoolSide.SellSide, range.Low, range.LowBarIndex, range.LowTimeUtc));
        range.Clear();
    }

    private LiquidityPool MakePool(
        PoolType type, PoolSide side, decimal price, int barIndex, DateTime timeUtc) => new()
    {
        Id = _idGenerator(),
        Side = side,
        Price = price,
        Type = type,
        CreatedBarIndex = barIndex,
        CreatedTimeUtc = timeUtc
    };

    /// <summary>Running high/low of one session, anchored to the bars that made the extremes
    /// so the drawn line starts where the level was formed.</summary>
    private sealed class SessionRange
    {
        public decimal High { get; private set; }
        public decimal Low { get; private set; }
        public int HighBarIndex { get; private set; } = -1;
        public int LowBarIndex { get; private set; } = -1;
        public DateTime HighTimeUtc { get; private set; }
        public DateTime LowTimeUtc { get; private set; }

        public bool HasData => HighBarIndex >= 0;

        public void Add(Bar bar)
        {
            if (!HasData || bar.High > High)
            {
                High = bar.High;
                HighBarIndex = bar.Index;
                HighTimeUtc = bar.OpenTimeUtc;
            }

            if (LowBarIndex < 0 || bar.Low < Low)
            {
                Low = bar.Low;
                LowBarIndex = bar.Index;
                LowTimeUtc = bar.OpenTimeUtc;
            }
        }

        public void Clear()
        {
            High = 0m;
            Low = 0m;
            HighBarIndex = -1;
            LowBarIndex = -1;
        }
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SessionPoolDetectorTests`
Expected: PASS, 13 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add session pool detector for overnight, IB and RTH ranges

A running session is deliberately not a pool: its extreme still moves, so arming
a sweep against it would mean tracking a level that walks away. Ranges freeze on
the first bar outside their window.

Pools anchor to the bar that made the extreme rather than the bar the session
closed on, so the drawn line starts where the level was actually formed."
```

---

### Task 9: `ReferenceLevelDetector`

PDH / PDL / PDC und PWH / PWL. Bei Index-Futures ist „Vortageshoch" mehrdeutig, deshalb der Schalter `UseFullSessionReferenceLevels`: RTH-only (Default) oder inklusive Globex.

**Files:**
- Create: `src/StopHunt.Core/Detectors/ReferenceLevelDetector.cs`
- Create: `tests/StopHunt.Core.Tests/Detectors/ReferenceLevelDetectorTests.cs`

**Interfaces:**
- Consumes: `Bar`, `LiquidityPool`, `SessionClock`, `StopHuntSettings`
- Produces:
  - `ReferenceLevelDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)`
  - `IReadOnlyList<LiquidityPool> OnBar(Bar bar)`
  - `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/Detectors/ReferenceLevelDetectorTests.cs`:

```csharp
using StopHunt.Core;
using StopHunt.Core.Detectors;
using Xunit;

namespace StopHunt.Core.Tests.Detectors;

public class ReferenceLevelDetectorTests
{
    private static readonly DateTime GlobexOpenUtc = new(2026, 1, 15, 23, 0, 0, DateTimeKind.Utc);

    /// <summary>One-hour bars from the Globex open. 24 bars is exactly one trading day,
    /// so bar 24 is the first bar of the next day and triggers the previous day's freeze.</summary>
    private static List<Bar> Bars(int count)
    {
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromHours(1));

        for (var i = 0; i < count; i++) builder.Bar(20000m, 19990m);
        return builder.Build().ToList();
    }

    private static List<LiquidityPool> Run(IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        var nextId = 0;
        var detector = new ReferenceLevelDetector(settings, new SessionClock(settings), () => nextId++);

        var pools = new List<LiquidityPool>();
        foreach (var bar in bars) pools.AddRange(detector.OnBar(bar));
        return pools;
    }

    // Landmarks for the 2026-01-16 trading day, in bar indices from the Globex open:
    //   bar 15 = 08:00 CT (overnight, outside RTH)
    //   bar 16 = 09:00 CT (inside RTH)
    //   bar 21 = 14:00 CT (inside RTH, last full RTH hour)
    //   bar 24 = 17:00 CT (Globex open, next trading day)

    [Fact]
    public void TheFirstDayProducesNoPoolsWhileItIsStillRunning()
    {
        Assert.Empty(Run(Bars(23)));
    }

    [Fact]
    public void PreviousDayLevelsAppearOnTheFirstBarOfTheNextTradingDay()
    {
        var pools = Run(Bars(25));

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.PrevDayHighLow));
        Assert.Single(pools, p => p.Type == PoolType.PrevDayClose);
    }

    [Fact]
    public void PreviousDayHighIgnoresOvernightByDefault()
    {
        var bars = Bars(25);
        bars[15] = bars[15] with { High = 20500m };   // overnight spike, must be ignored
        bars[16] = bars[16] with { High = 20100m };   // RTH high

        var pools = Run(bars);

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20100m, pdh.Price);
    }

    [Fact]
    public void PreviousDayHighIncludesOvernightWhenFullSessionIsEnabled()
    {
        var bars = Bars(25);
        bars[15] = bars[15] with { High = 20500m };
        bars[16] = bars[16] with { High = 20100m };

        var pools = Run(bars, new StopHuntSettings { UseFullSessionReferenceLevels = true });

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20500m, pdh.Price);
    }

    [Fact]
    public void PreviousDayLowUsesTheLowestQualifyingBar()
    {
        var bars = Bars(25);
        bars[18] = bars[18] with { Low = 19800m };

        var pools = Run(bars);

        var pdl = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.SellSide);
        Assert.Equal(19800m, pdl.Price);
    }

    [Fact]
    public void PreviousDayCloseIsTheCloseOfTheLastQualifyingBar()
    {
        var bars = Bars(25);
        bars[21] = bars[21] with { Close = 20042m };

        var pools = Run(bars);

        Assert.Equal(20042m, pools.Single(p => p.Type == PoolType.PrevDayClose).Price);
    }

    [Fact]
    public void PreviousDayCloseIsRegisteredAsABuySidePool()
    {
        // PDC is a magnet rather than a one-sided stop cluster. It is filed on the buy
        // side by convention so the renderer has a side to colour it with; strength keeps
        // it visually quiet.
        var pools = Run(Bars(25));

        Assert.Equal(PoolSide.BuySide, pools.Single(p => p.Type == PoolType.PrevDayClose).Side);
    }

    [Fact]
    public void ADayWithNoRthBarsProducesNoPreviousDayLevels()
    {
        // A data gap covering the whole session must not emit a zero-priced level.
        var builder = BarBuilder.Create()
            .StartingAt(GlobexOpenUtc)
            .WithBarLength(TimeSpan.FromHours(1));

        for (var i = 0; i < 8; i++) builder.Bar(20000m, 19990m);   // overnight only
        builder.StartingAt(GlobexOpenUtc.AddDays(1)).Bar(20000m, 19990m);

        Assert.Empty(Run(builder.Build()));
    }

    [Fact]
    public void PreviousWeekLevelsAppearAfterTheWeekRolls()
    {
        // 2026-01-15 is a Thursday, so 8 days of bars crosses one week boundary.
        var pools = Run(Bars(24 * 9));

        Assert.Equal(2, pools.Count(p => p.Type == PoolType.PrevWeekHighLow));
    }

    [Fact]
    public void PreviousWeekHighIsTheHighestOfThatWeek()
    {
        var bars = Bars(24 * 9);
        bars[16] = bars[16] with { High = 20300m };   // Friday RTH of week one

        var pools = Run(bars);

        var pwh = pools.Single(p => p.Type == PoolType.PrevWeekHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(20300m, pwh.Price);
    }

    [Fact]
    public void PoolsAnchorToTheBarThatMadeTheExtreme()
    {
        var bars = Bars(25);
        bars[18] = bars[18] with { High = 20200m };

        var pools = Run(bars);

        var pdh = pools.Single(p => p.Type == PoolType.PrevDayHighLow && p.Side == PoolSide.BuySide);
        Assert.Equal(18, pdh.CreatedBarIndex);
    }

    [Fact]
    public void ResetDropsTheAccumulatedDay()
    {
        var settings = new StopHuntSettings();
        var nextId = 0;
        var detector = new ReferenceLevelDetector(settings, new SessionClock(settings), () => nextId++);
        var bars = Bars(25);

        for (var i = 0; i < 24; i++) detector.OnBar(bars[i]);
        detector.Reset();

        Assert.Empty(detector.OnBar(bars[24]));
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter ReferenceLevelDetectorTests`
Expected: FAIL — `ReferenceLevelDetector` existiert nicht.

- [ ] **Step 3: `ReferenceLevelDetector` schreiben**

`src/StopHunt.Core/Detectors/ReferenceLevelDetector.cs`:

```csharp
using System.Globalization;

namespace StopHunt.Core.Detectors;

/// <summary>
/// Previous day high/low/close and previous week high/low.
///
/// For index futures "yesterday's high" is ambiguous: the RTH high and the full-session
/// high including Globex are different prices, and both are levels traders watch.
/// UseFullSessionReferenceLevels picks which one this detector reports.
/// </summary>
public sealed class ReferenceLevelDetector
{
    private readonly StopHuntSettings _settings;
    private readonly SessionClock _clock;
    private readonly Func<int> _idGenerator;

    private readonly PeriodRange _day = new();
    private readonly PeriodRange _week = new();

    private DateOnly? _tradingDay;
    private int? _weekKey;

    public ReferenceLevelDetector(StopHuntSettings settings, SessionClock clock, Func<int> idGenerator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _idGenerator = idGenerator ?? throw new ArgumentNullException(nameof(idGenerator));
    }

    public void Reset()
    {
        _day.Clear();
        _week.Clear();
        _tradingDay = null;
        _weekKey = null;
    }

    public IReadOnlyList<LiquidityPool> OnBar(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        var created = new List<LiquidityPool>(3);
        var day = _clock.TradingDay(bar.OpenTimeUtc);
        var week = WeekKey(day);

        if (_tradingDay is not null && day != _tradingDay)
            FreezeDay(created);

        if (_weekKey is not null && week != _weekKey)
            FreezeWeek(created);

        _tradingDay = day;
        _weekKey = week;

        if (Qualifies(bar))
        {
            _day.Add(bar);
            _week.Add(bar);
        }

        return created;
    }

    /// <summary>Whether a bar counts toward the reference levels. RTH-only by default,
    /// because that is the range most participants quote.</summary>
    private bool Qualifies(Bar bar)
        => _settings.UseFullSessionReferenceLevels || _clock.IsInRth(bar.OpenTimeUtc);

    private static int WeekKey(DateOnly day)
    {
        var date = day.ToDateTime(TimeOnly.MinValue);
        var week = ISOWeek.GetWeekOfYear(date);
        return ISOWeek.GetYear(date) * 100 + week;
    }

    private void FreezeDay(List<LiquidityPool> created)
    {
        if (!_day.HasData)
            return;

        created.Add(MakePool(PoolType.PrevDayHighLow, PoolSide.BuySide,
                             _day.High, _day.HighBarIndex, _day.HighTimeUtc));
        created.Add(MakePool(PoolType.PrevDayHighLow, PoolSide.SellSide,
                             _day.Low, _day.LowBarIndex, _day.LowTimeUtc));

        // PDC is a magnet rather than a one-sided stop cluster; it is filed on the buy
        // side purely so the renderer has a side to colour it with.
        created.Add(MakePool(PoolType.PrevDayClose, PoolSide.BuySide,
                             _day.Close, _day.CloseBarIndex, _day.CloseTimeUtc));

        _day.Clear();
    }

    private void FreezeWeek(List<LiquidityPool> created)
    {
        if (!_week.HasData)
            return;

        created.Add(MakePool(PoolType.PrevWeekHighLow, PoolSide.BuySide,
                             _week.High, _week.HighBarIndex, _week.HighTimeUtc));
        created.Add(MakePool(PoolType.PrevWeekHighLow, PoolSide.SellSide,
                             _week.Low, _week.LowBarIndex, _week.LowTimeUtc));

        _week.Clear();
    }

    private LiquidityPool MakePool(
        PoolType type, PoolSide side, decimal price, int barIndex, DateTime timeUtc) => new()
    {
        Id = _idGenerator(),
        Side = side,
        Price = price,
        Type = type,
        CreatedBarIndex = barIndex,
        CreatedTimeUtc = timeUtc
    };

    /// <summary>Running high/low/close over an arbitrary period, anchored to the bars
    /// that produced each value.</summary>
    private sealed class PeriodRange
    {
        public decimal High { get; private set; }
        public decimal Low { get; private set; }
        public decimal Close { get; private set; }
        public int HighBarIndex { get; private set; } = -1;
        public int LowBarIndex { get; private set; } = -1;
        public int CloseBarIndex { get; private set; } = -1;
        public DateTime HighTimeUtc { get; private set; }
        public DateTime LowTimeUtc { get; private set; }
        public DateTime CloseTimeUtc { get; private set; }

        public bool HasData => HighBarIndex >= 0;

        public void Add(Bar bar)
        {
            if (!HasData || bar.High > High)
            {
                High = bar.High;
                HighBarIndex = bar.Index;
                HighTimeUtc = bar.OpenTimeUtc;
            }

            if (LowBarIndex < 0 || bar.Low < Low)
            {
                Low = bar.Low;
                LowBarIndex = bar.Index;
                LowTimeUtc = bar.OpenTimeUtc;
            }

            Close = bar.Close;
            CloseBarIndex = bar.Index;
            CloseTimeUtc = bar.OpenTimeUtc;
        }

        public void Clear()
        {
            High = 0m;
            Low = 0m;
            Close = 0m;
            HighBarIndex = -1;
            LowBarIndex = -1;
            CloseBarIndex = -1;
        }
    }
}
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter ReferenceLevelDetectorTests`
Expected: PASS, 12 Tests.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "Add reference level detector for PDH/PDL/PDC and PWH/PWL

For index futures 'yesterday's high' is ambiguous - the RTH high and the
full-session high including Globex are different prices and both get watched.
UseFullSessionReferenceLevels picks which one is reported; RTH-only is the
default because that is the range most participants quote.

A period with no qualifying bars emits nothing rather than a zero-priced level,
so a data gap cannot plant a phantom pool at price 0."
```

---

### Task 10: `SweepTracker`

Der Zustandsautomat. Hier entstehen die klassischen Fehler — Off-by-one an den Schwellen und die Frage, wer gewinnt, wenn Reclaim und Ablauf in dieselbe Bar fallen. Die Tests decken beides explizit ab.

Der Tracker liefert **nur Geometrie**. Der Orderflow-Score kommt in Task 11 dazu, zusammengesetzt wird in Task 12.

**Files:**
- Create: `src/StopHunt.Core/ArmedSweep.cs`
- Create: `src/StopHunt.Core/SweepGeometry.cs`
- Create: `src/StopHunt.Core/SweepTracker.cs`
- Create: `tests/StopHunt.Core.Tests/SweepTrackerTests.cs`

**Interfaces:**
- Consumes: `LiquidityPool`, `Bar`, `PoolSide`, `SweepState`, `StopHuntSettings`
- Produces:
  - `ArmedSweep` — laufender Durchstich
  - `SweepGeometry` — bestätigter Hunt, reine Geometrie
  - `SweepTrackerResult(IReadOnlyList<LiquidityPool> NewlyArmed, IReadOnlyList<SweepGeometry> Confirmed, IReadOnlyList<ArmedSweep> Expired)`
  - `SweepTracker(StopHuntSettings settings)` mit `SweepTrackerResult OnBar(IReadOnlyList<LiquidityPool> activePools, Bar bar)`, `IReadOnlyList<ArmedSweep> ArmedSweeps`, `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/SweepTrackerTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class SweepTrackerTests
{
    private const decimal Level = 20000m;

    private static LiquidityPool Pool(PoolSide side = PoolSide.BuySide) => new()
    {
        Id = 1,
        Side = side,
        Price = Level,
        Type = PoolType.EqualHighLow,
        CreatedBarIndex = 0,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)
    };

    /// <summary>One-minute bars starting at a fixed time, so a 300 second window is
    /// exactly five bars and the boundary cases are easy to line up.</summary>
    private static Bar BarAt(int index, decimal high, decimal low)
    {
        var open = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc).AddMinutes(index);
        return new Bar(index, open, open.AddMinutes(1), (high + low) / 2m, high, low,
                       (high + low) / 2m, 100m, []);
    }

    private static (SweepTracker Tracker, StopHuntSettings Settings) NewTracker(
        StopHuntSettings? settings = null)
    {
        settings ??= new StopHuntSettings();
        return (new SweepTracker(settings), settings);
    }

    // ---- Arming ----

    [Fact]
    public void ArmsWhenPenetrationReachesTheMinimumExactly()
    {
        // MinPenetrationTicks 2 x 0.25 = 0.50 above the level.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        var result = tracker.OnBar([pool], BarAt(1, Level + 0.50m, Level - 1m));

        Assert.Single(result.NewlyArmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotArmOneTickShortOfTheMinimum()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level + 0.25m, Level - 1m));

        Assert.Empty(result.NewlyArmed);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotArmOnATouchThatStopsAtTheLevel()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level, Level - 5m));

        Assert.Empty(result.NewlyArmed);
    }

    [Fact]
    public void ArmsOnlyOncePerPool()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level - 1m));
        var second = tracker.OnBar([pool], BarAt(2, Level + 3m, Level - 1m));

        Assert.Empty(second.NewlyArmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void IgnoresPoolsThatAreAlreadyConsumed()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();
        pool.State = PoolState.Consumed;

        var result = tracker.OnBar([pool], BarAt(1, Level + 5m, Level - 1m));

        Assert.Empty(result.NewlyArmed);
    }

    // ---- Confirming ----

    [Fact]
    public void ConfirmsWhenReclaimReachesTheBufferExactly()
    {
        // ReclaimBufferTicks 10 x 0.25 = 2.50 below the level.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 2.50m));

        Assert.Single(result.Confirmed);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void DoesNotConfirmOneTickShortOfTheBuffer()
    {
        // The buffer exists to filter chop right at the edge, so 'nearly back' is not back.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 2.25m));

        Assert.Empty(result.Confirmed);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void ArmAndReclaimInsideOneBarStillConfirms()
    {
        var (tracker, _) = NewTracker();

        var result = tracker.OnBar([Pool()], BarAt(1, Level + 5m, Level - 5m));

        Assert.Single(result.NewlyArmed);
        Assert.Single(result.Confirmed);
    }

    // ---- Expiry ----

    [Fact]
    public void ExpiresOnceTheWindowIsExceeded()
    {
        // Window 300s. Armed at bar 1 (00:01), bar 6 closes at 00:07 = 360s later.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 5; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(6, Level + 2m, Level + 1m));

        Assert.Single(result.Expired);
        Assert.Empty(tracker.ArmedSweeps);
    }

    [Fact]
    public void SurvivesExactlyAtTheWindowBoundary()
    {
        // Armed at 00:01, bar 5 closes at 00:06 = exactly 300s. The check is strictly
        // greater than, so this is still alive.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 4; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(5, Level + 2m, Level + 1m));

        Assert.Empty(result.Expired);
        Assert.Single(tracker.ArmedSweeps);
    }

    [Fact]
    public void ReclaimBeatsExpiryWhenBothLandOnTheSameBar()
    {
        // Deliberate precedence: if the market came back, it was a hunt, even if the
        // bar that brought it back is also the one that runs out the clock.
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        for (var i = 2; i <= 5; i++) tracker.OnBar([pool], BarAt(i, Level + 2m, Level + 1m));

        var result = tracker.OnBar([pool], BarAt(6, Level + 2m, Level - 5m));

        Assert.Single(result.Confirmed);
        Assert.Empty(result.Expired);
    }

    [Fact]
    public void MaxReturnBarsCapsTheWindowWhenSet()
    {
        var (tracker, _) = NewTracker(new StopHuntSettings { MaxReturnBars = 2 });
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        tracker.OnBar([pool], BarAt(2, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(4, Level + 2m, Level + 1m));

        Assert.Single(result.Expired);
    }

    [Fact]
    public void MaxReturnBarsIsIgnoredWhenZero()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 2m, Level + 1m));

        Assert.Empty(result.Expired);
    }

    // ---- Metrics ----

    [Fact]
    public void TracksTheFurthestExtremeReached()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 2m, Level + 1m));
        tracker.OnBar([pool], BarAt(2, Level + 7m, Level + 1m));
        tracker.OnBar([pool], BarAt(3, Level + 3m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(4, Level + 1m, Level - 5m));

        Assert.Equal(Level + 7m, result.Confirmed[0].ExtremePrice);
    }

    [Fact]
    public void ReportsPenetrationInTicks()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(2, Level + 1m, Level - 5m));

        Assert.Equal(20m, result.Confirmed[0].PenetrationTicks);   // 5.00 / 0.25
    }

    [Fact]
    public void ReportsSecondsBeyondTheLevel()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));   // opens 00:01
        var result = tracker.OnBar([pool], BarAt(3, Level + 1m, Level - 5m));   // closes 00:04

        Assert.Equal(180d, result.Confirmed[0].SecondsBeyond);
    }

    [Fact]
    public void ReclaimSpeedIsPenetrationOverDuration()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool();

        tracker.OnBar([pool], BarAt(1, Level + 5m, Level + 1m));
        var result = tracker.OnBar([pool], BarAt(3, Level + 1m, Level - 5m));

        Assert.Equal(20d / 180d, result.Confirmed[0].ReclaimSpeedTicksPerSec, precision: 6);
    }

    // ---- Sell side ----

    [Fact]
    public void MirrorsTheWholeCycleOnTheSellSide()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool(PoolSide.SellSide);

        var armed = tracker.OnBar([pool], BarAt(1, Level - 1m, Level - 0.50m));
        Assert.Single(armed.NewlyArmed);

        var confirmed = tracker.OnBar([pool], BarAt(2, Level + 2.50m, Level - 1m));
        Assert.Single(confirmed.Confirmed);
        Assert.Equal(PoolSide.SellSide, confirmed.Confirmed[0].Side);
    }

    [Fact]
    public void SellSideExtremeIsTheLowestLow()
    {
        var (tracker, _) = NewTracker();
        var pool = Pool(PoolSide.SellSide);

        tracker.OnBar([pool], BarAt(1, Level - 1m, Level - 3m));
        tracker.OnBar([pool], BarAt(2, Level - 1m, Level - 9m));
        var result = tracker.OnBar([pool], BarAt(3, Level + 3m, Level - 2m));

        Assert.Equal(Level - 9m, result.Confirmed[0].ExtremePrice);
        Assert.Equal(36m, result.Confirmed[0].PenetrationTicks);
    }

    [Fact]
    public void ResetClearsArmedSweeps()
    {
        var (tracker, _) = NewTracker();
        tracker.OnBar([Pool()], BarAt(1, Level + 2m, Level + 1m));

        tracker.Reset();

        Assert.Empty(tracker.ArmedSweeps);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SweepTrackerTests`
Expected: FAIL — `SweepTracker` existiert nicht.

- [ ] **Step 3: Ergebnistypen schreiben**

`src/StopHunt.Core/ArmedSweep.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>A penetration in progress: price is through the level and the return clock is running.</summary>
public sealed class ArmedSweep
{
    public required LiquidityPool Pool { get; init; }
    public required int ArmBarIndex { get; init; }
    public required DateTime ArmTimeUtc { get; init; }

    /// <summary>Furthest price reached beyond the level so far.</summary>
    public required decimal ExtremePrice { get; set; }

    public SweepState State { get; set; } = SweepState.Armed;
}
```

`src/StopHunt.Core/SweepGeometry.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// A confirmed hunt, geometry only. The orderflow metrics and the score are added
/// separately so the state machine stays independent of how sweeps are graded.
/// </summary>
public sealed record SweepGeometry(
    LiquidityPool Pool,
    PoolSide Side,
    int ArmBarIndex,
    int ConfirmBarIndex,
    DateTime ArmTimeUtc,
    DateTime ConfirmTimeUtc,
    decimal ExtremePrice,
    decimal PenetrationTicks,
    double SecondsBeyond,
    double ReclaimSpeedTicksPerSec);

/// <summary>What one bar did to the tracked sweeps.</summary>
public sealed record SweepTrackerResult(
    IReadOnlyList<LiquidityPool> NewlyArmed,
    IReadOnlyList<SweepGeometry> Confirmed,
    IReadOnlyList<ArmedSweep> Expired);
```

- [ ] **Step 4: `SweepTracker` schreiben**

`src/StopHunt.Core/SweepTracker.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// The state machine: Idle -> Armed on penetration, then Confirmed on reclaim inside
/// the window or Expired when it runs out.
///
/// Penetration depth is deliberately not a filter. The market can take a level by five
/// ticks or fifty and either way the stops behind it are gone; only whether price comes
/// back decides whether it was a hunt or a genuine breakout.
/// </summary>
public sealed class SweepTracker
{
    private readonly StopHuntSettings _settings;
    private readonly List<ArmedSweep> _armed = [];

    public SweepTracker(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public IReadOnlyList<ArmedSweep> ArmedSweeps => _armed;

    public void Reset() => _armed.Clear();

    public SweepTrackerResult OnBar(IReadOnlyList<LiquidityPool> activePools, Bar bar)
    {
        ArgumentNullException.ThrowIfNull(activePools);
        ArgumentNullException.ThrowIfNull(bar);

        var newlyArmed = ArmNewPenetrations(activePools, bar);
        var (confirmed, expired) = AdvanceArmedSweeps(bar);

        return new SweepTrackerResult(newlyArmed, confirmed, expired);
    }

    private List<LiquidityPool> ArmNewPenetrations(IReadOnlyList<LiquidityPool> activePools, Bar bar)
    {
        var minPenetration = _settings.TicksToPrice(_settings.MinPenetrationTicks);
        var armed = new List<LiquidityPool>();

        foreach (var pool in activePools)
        {
            if (!pool.IsActive || _armed.Any(a => a.Pool.Id == pool.Id))
                continue;

            var extreme = pool.Side == PoolSide.BuySide ? bar.High : bar.Low;
            var penetrated = pool.Side == PoolSide.BuySide
                ? extreme >= pool.Price + minPenetration
                : extreme <= pool.Price - minPenetration;

            if (!penetrated)
                continue;

            _armed.Add(new ArmedSweep
            {
                Pool = pool,
                ArmBarIndex = bar.Index,
                ArmTimeUtc = bar.OpenTimeUtc,
                ExtremePrice = extreme
            });

            armed.Add(pool);
        }

        return armed;
    }

    private (List<SweepGeometry> Confirmed, List<ArmedSweep> Expired) AdvanceArmedSweeps(Bar bar)
    {
        var reclaimBuffer = _settings.TicksToPrice(_settings.ReclaimBufferTicks);
        var confirmed = new List<SweepGeometry>();
        var expired = new List<ArmedSweep>();

        foreach (var sweep in _armed.ToList())
        {
            var side = sweep.Pool.Side;

            sweep.ExtremePrice = side == PoolSide.BuySide
                ? Math.Max(sweep.ExtremePrice, bar.High)
                : Math.Min(sweep.ExtremePrice, bar.Low);

            var reclaimed = side == PoolSide.BuySide
                ? bar.Low <= sweep.Pool.Price - reclaimBuffer
                : bar.High >= sweep.Pool.Price + reclaimBuffer;

            // Reclaim is checked before expiry on purpose: if the market came back, it was
            // a hunt, even on the bar that also runs out the clock.
            if (reclaimed)
            {
                sweep.State = SweepState.Confirmed;
                confirmed.Add(BuildGeometry(sweep, bar));
                _armed.Remove(sweep);
                continue;
            }

            if (HasExpired(sweep, bar))
            {
                sweep.State = SweepState.Expired;
                expired.Add(sweep);
                _armed.Remove(sweep);
            }
        }

        return (confirmed, expired);
    }

    private bool HasExpired(ArmedSweep sweep, Bar bar)
    {
        var elapsed = (bar.CloseTimeUtc - sweep.ArmTimeUtc).TotalSeconds;
        if (elapsed > _settings.ReturnWindowSeconds)
            return true;

        return _settings.MaxReturnBars > 0
               && bar.Index - sweep.ArmBarIndex > _settings.MaxReturnBars;
    }

    private SweepGeometry BuildGeometry(ArmedSweep sweep, Bar bar)
    {
        var pool = sweep.Pool;

        var penetration = pool.Side == PoolSide.BuySide
            ? sweep.ExtremePrice - pool.Price
            : pool.Price - sweep.ExtremePrice;

        var penetrationTicks = _settings.PriceToTicks(penetration);
        var seconds = (bar.CloseTimeUtc - sweep.ArmTimeUtc).TotalSeconds;

        // A zero-length window means penetration and reclaim landed in the same instant,
        // which is as fast as a reclaim gets — report the raw tick count rather than
        // dividing by zero.
        var speed = seconds > 0d ? (double)penetrationTicks / seconds : (double)penetrationTicks;

        return new SweepGeometry(
            Pool: pool,
            Side: pool.Side,
            ArmBarIndex: sweep.ArmBarIndex,
            ConfirmBarIndex: bar.Index,
            ArmTimeUtc: sweep.ArmTimeUtc,
            ConfirmTimeUtc: bar.CloseTimeUtc,
            ExtremePrice: sweep.ExtremePrice,
            PenetrationTicks: penetrationTicks,
            SecondsBeyond: seconds,
            ReclaimSpeedTicksPerSec: speed);
    }
}
```

- [ ] **Step 5: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter SweepTrackerTests`
Expected: PASS, 20 Tests.

- [ ] **Step 6: Commit**

```bash
git add -A
git commit -m "Add sweep tracker state machine

Penetration depth is deliberately not a filter: the market can take a level by
five ticks or fifty and either way the stops behind it are gone. Only whether
price returns inside the window decides hunt versus genuine breakout.

Reclaim is checked before expiry so a bar that both brings price back and runs
out the clock counts as a hunt. The window boundary itself is inclusive - expiry
needs strictly more elapsed time than the window."
```

---

### Task 11: `OrderflowScorer`

Die Footprint-Auswertung. Alle Metriken werden über die Bars von `ArmBarIndex` bis `ConfirmBarIndex` berechnet, und darin nur über die Preis-Level **jenseits** des Pool-Levels.

**Eine bewusste Abweichung von der Spec-Formel.** Die Spec definiert `VolumeRatio` als „Gesamtvolumen der Fenster-Bars ÷ SMA(Volumen)". Das vergleicht eine Summe mit einem Durchschnitt: Ein Sweep über sechs Bars bekäme allein durch seine Dauer den sechsfachen Wert eines Sweeps über eine Bar, bei identischer Aktivität. Der Plan implementiert stattdessen **Durchschnittsvolumen pro Fenster-Bar ÷ SMA**. Damit misst die Kennzahl, was sie messen soll — Aktivität gegenüber der Norm, nicht Dauer.

**Files:**
- Create: `src/StopHunt.Core/OrderflowMetrics.cs`
- Create: `src/StopHunt.Core/OrderflowScorer.cs`
- Create: `tests/StopHunt.Core.Tests/OrderflowScorerTests.cs`
- Modify: `docs/superpowers/specs/2026-08-01-stop-hunt-indicator-design.md` (VolumeRatio-Formel korrigieren)

**Interfaces:**
- Consumes: `Bar`, `PriceLevel`, `SweepGeometry`, `PoolSide`, `StopHuntSettings`
- Produces:
  - `OrderflowMetrics(decimal TrappedVolume, decimal SweepDelta, double AbsorptionRatio, double VolumeRatio, int FailedImbalanceCount)`
  - `OrderflowScorer(StopHuntSettings settings)` mit `OrderflowMetrics ComputeMetrics(IReadOnlyList<Bar> bars, SweepGeometry geometry)` und `double ComputeScore(OrderflowMetrics metrics, SweepGeometry geometry)`

- [ ] **Step 1: Spec-Formel korrigieren**

In `docs/superpowers/specs/2026-08-01-stop-hunt-indicator-design.md`, Abschnitt 7.3, die `VolumeRatio`-Zeile ersetzen durch:

```
| `VolumeRatio` | Durchschnittsvolumen pro Bar im Fenster ÷ SMA(Volumen, `VolumeAvgPeriod`) der Bars vor dem Durchstich | Volumen-Spike |
```

Und darunter ergänzen:

```
Bewusst der Durchschnitt pro Bar, nicht die Summe: sonst würde ein länger dauernder Sweep
allein durch seine Dauer wie ein Volumen-Spike aussehen.
```

- [ ] **Step 2: Failing tests schreiben**

`tests/StopHunt.Core.Tests/OrderflowScorerTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class OrderflowScorerTests
{
    private const decimal Level = 20000m;

    private static LiquidityPool Pool(PoolSide side = PoolSide.BuySide) => new()
    {
        Id = 1,
        Side = side,
        Price = Level,
        Type = PoolType.EqualHighLow,
        CreatedBarIndex = 0,
        CreatedTimeUtc = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)
    };

    private static SweepGeometry Geometry(
        int armBar = 1,
        int confirmBar = 1,
        decimal extreme = Level + 1m,
        PoolSide side = PoolSide.BuySide,
        double seconds = 60d,
        double speed = 0.5d)
    {
        var start = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        return new SweepGeometry(
            Pool(side), side, armBar, confirmBar,
            start.AddMinutes(armBar), start.AddMinutes(confirmBar + 1),
            extreme, PenetrationTicks: 4m, SecondsBeyond: seconds, ReclaimSpeedTicksPerSec: speed);
    }

    /// <summary>Bar 0 is padding for the volume average; bar 1 carries the sweep footprint.</summary>
    private static IReadOnlyList<Bar> BarsWithSweepLevels(
        params (decimal Price, decimal Bid, decimal Ask)[] cells)
        => BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m)
            .WithLevels(cells)
            .Build();

    // ---- Trapped volume and delta ----

    [Fact]
    public void TrappedVolumeCountsOnlyLevelsBeyondThePool()
    {
        var bars = BarsWithSweepLevels(
            (Level - 0.25m, 50m, 50m),     // below the level, not trapped
            (Level, 10m, 10m),             // at the level, not beyond
            (Level + 0.25m, 20m, 30m),
            (Level + 0.50m, 5m, 15m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(70m, metrics.TrappedVolume);   // 50 + 20
    }

    [Fact]
    public void SweepDeltaSumsAggressionBeyondTheLevel()
    {
        var bars = BarsWithSweepLevels(
            (Level + 0.25m, 20m, 30m),     // delta +10
            (Level + 0.50m, 5m, 15m));     // delta +10

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(20m, metrics.SweepDelta);
    }

    [Fact]
    public void SellSideCountsLevelsBelowThePool()
    {
        var bars = BarBuilder.Create()
            .Bar(Level + 5m, Level, volume: 100m)
            .Bar(Level + 2m, Level - 2m)
            .WithLevels((Level - 0.50m, 30m, 10m), (Level, 5m, 5m), (Level + 0.25m, 9m, 9m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(side: PoolSide.SellSide, extreme: Level - 0.50m));

        Assert.Equal(40m, metrics.TrappedVolume);
        Assert.Equal(-20m, metrics.SweepDelta);
    }

    [Fact]
    public void MetricsAggregateAcrossEveryBarInTheWindow()
    {
        var bars = BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 10m, 10m))
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 10m, 10m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 1, confirmBar: 2));

        Assert.Equal(40m, metrics.TrappedVolume);
    }

    // ---- Absorption ----

    [Fact]
    public void AbsorptionRatioComparesTheExtremeCellToItsNeighbours()
    {
        // Extreme cell 300 against three neighbours averaging 100 -> ratio 3.
        var bars = BarsWithSweepLevels(
            (Level + 0.25m, 50m, 50m),
            (Level + 0.50m, 50m, 50m),
            (Level + 0.75m, 50m, 50m),
            (Level + 1.00m, 150m, 150m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 1.00m));

        Assert.Equal(3d, metrics.AbsorptionRatio, precision: 6);
    }

    [Fact]
    public void AbsorptionIsNeutralWhenThereAreNoNeighbourCells()
    {
        var bars = BarsWithSweepLevels((Level + 0.25m, 100m, 100m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.25m));

        Assert.Equal(1d, metrics.AbsorptionRatio);
    }

    // ---- Failed imbalances ----

    [Fact]
    public void CountsStackedBuyImbalancesAboveTheLevel()
    {
        // Ask at price p against bid at p-1: 90 vs 10 and 90 vs 10 are both 3x or better.
        var bars = BarsWithSweepLevels(
            (Level, 10m, 10m),
            (Level + 0.25m, 10m, 90m),
            (Level + 0.50m, 10m, 90m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.50m));

        Assert.Equal(2, metrics.FailedImbalanceCount);
    }

    [Fact]
    public void BalancedFootprintProducesNoImbalances()
    {
        var bars = BarsWithSweepLevels(
            (Level, 50m, 50m),
            (Level + 0.25m, 50m, 50m),
            (Level + 0.50m, 50m, 50m));

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(extreme: Level + 0.50m));

        Assert.Equal(0, metrics.FailedImbalanceCount);
    }

    // ---- Volume ratio ----

    [Fact]
    public void VolumeRatioComparesPerBarVolumeAgainstThePrecedingAverage()
    {
        var bars = BarBuilder.Create()
            .Flat(0, 0m, 0m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 125m, 125m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 2, confirmBar: 2));

        Assert.Equal(2.5d, metrics.VolumeRatio, precision: 6);
    }

    [Fact]
    public void VolumeRatioIsNeutralWhenThereIsNoHistory()
    {
        var bars = BarBuilder.Create()
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 0, confirmBar: 0));

        Assert.Equal(1d, metrics.VolumeRatio);
    }

    [Fact]
    public void ALongerSweepIsNotTreatedAsAVolumeSpikeForItsLengthAlone()
    {
        // Two bars at exactly the average rate must still score a ratio of 1.
        var bars = BarBuilder.Create()
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level, Level - 5m, volume: 100m)
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Bar(Level + 2m, Level - 2m).WithLevels((Level + 0.25m, 50m, 50m))
            .Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry(armBar: 2, confirmBar: 3));

        Assert.Equal(1d, metrics.VolumeRatio, precision: 6);
    }

    // ---- Score ----

    [Fact]
    public void ScoreIsZeroWhenNothingConfirms()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, AbsorptionRatio: 1d, VolumeRatio: 1d, 0);

        Assert.Equal(0d, scorer.ComputeScore(metrics, Geometry(speed: 0d)));
    }

    [Fact]
    public void ScoreIsTenWhenEveryComponentSaturates()
    {
        var settings = new StopHuntSettings();
        var scorer = new OrderflowScorer(settings);
        var metrics = new OrderflowMetrics(
            TrappedVolume: 1000m,
            SweepDelta: 1000m,
            AbsorptionRatio: 10d,
            VolumeRatio: 10d,
            FailedImbalanceCount: 10);

        Assert.Equal(10d, scorer.ComputeScore(metrics, Geometry(speed: 100d)), precision: 6);
    }

    [Fact]
    public void OnlyDeltaInTheDirectionOfTheTrapCounts()
    {
        // Buy-side sweep: aggressive buying into the high is the signal that those buyers
        // were the stops. Aggressive selling up there means something else happened.
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var trapped = new OrderflowMetrics(100m, SweepDelta: 100m, 1d, 1d, 0);
        var inverted = new OrderflowMetrics(100m, SweepDelta: -100m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(trapped, Geometry(speed: 0d)) > 0d);
        Assert.Equal(0d, scorer.ComputeScore(inverted, Geometry(speed: 0d)));
    }

    [Fact]
    public void SellSideDeltaDivergenceUsesTheOppositeSign()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(100m, SweepDelta: -100m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(metrics, Geometry(side: PoolSide.SellSide, speed: 0d)) > 0d);
    }

    [Fact]
    public void ScoreStaysOnTheZeroToTenScaleWhenWeightsAreEdited()
    {
        // The user is expected to retune these against live charts, so the scale must
        // survive weights that do not sum to one.
        var settings = new StopHuntSettings
        {
            WeightDeltaDivergence = 3.0,
            WeightAbsorption = 3.0,
            WeightVolumeSpike = 3.0,
            WeightFailedImbalances = 3.0,
            WeightReclaimSpeed = 3.0
        };
        var metrics = new OrderflowMetrics(1000m, 1000m, 10d, 10d, 10);

        Assert.Equal(10d, new OrderflowScorer(settings).ComputeScore(metrics, Geometry(speed: 100d)),
                     precision: 6);
    }

    [Fact]
    public void ScoreIsZeroWhenAllWeightsAreZero()
    {
        var settings = new StopHuntSettings
        {
            WeightDeltaDivergence = 0, WeightAbsorption = 0, WeightVolumeSpike = 0,
            WeightFailedImbalances = 0, WeightReclaimSpeed = 0
        };
        var metrics = new OrderflowMetrics(1000m, 1000m, 10d, 10d, 10);

        Assert.Equal(0d, new OrderflowScorer(settings).ComputeScore(metrics, Geometry(speed: 100d)));
    }

    // ---- Degradation ----

    [Fact]
    public void BarsWithoutFootprintYieldZeroedOrderflowMetrics()
    {
        var bars = BarBuilder.Create().Bar(Level, Level - 5m).Bar(Level + 2m, Level - 2m).Build();

        var metrics = new OrderflowScorer(new StopHuntSettings())
            .ComputeMetrics(bars, Geometry());

        Assert.Equal(0m, metrics.TrappedVolume);
        Assert.Equal(0m, metrics.SweepDelta);
        Assert.Equal(1d, metrics.AbsorptionRatio);
        Assert.Equal(0, metrics.FailedImbalanceCount);
    }

    [Fact]
    public void ReclaimSpeedStillScoresWhenFootprintIsMissing()
    {
        // The geometry is sound even without footprint, so the event should not be
        // silently graded as worthless.
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, 1d, 1d, 0);

        Assert.True(scorer.ComputeScore(metrics, Geometry(speed: 100d)) > 0d);
    }

    [Fact]
    public void AnInstantReclaimScoresFullSpeed()
    {
        var scorer = new OrderflowScorer(new StopHuntSettings());
        var metrics = new OrderflowMetrics(0m, 0m, 1d, 1d, 0);
        var settings = new StopHuntSettings();

        var score = scorer.ComputeScore(metrics, Geometry(seconds: 0d, speed: 0d));

        Assert.Equal(10d * settings.WeightReclaimSpeed, score, precision: 6);
    }
}
```

- [ ] **Step 3: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter OrderflowScorerTests`
Expected: FAIL — `OrderflowScorer` existiert nicht.

- [ ] **Step 4: `OrderflowMetrics` schreiben**

`src/StopHunt.Core/OrderflowMetrics.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// What the footprint says about a sweep. All values are measured over the bars from
/// arming to confirmation, and within those only over the price levels beyond the pool.
/// </summary>
/// <param name="TrappedVolume">Contracts traded beyond the level — the number of traders
/// now offside. The most legible figure in the whole indicator.</param>
/// <param name="SweepDelta">Aggressive buying minus aggressive selling beyond the level.</param>
/// <param name="AbsorptionRatio">Volume in the extreme cell against its neighbours. High
/// values are the fingerprint of a passive bot refilling the level.</param>
/// <param name="VolumeRatio">Per-bar volume in the window against the preceding average.</param>
/// <param name="FailedImbalanceCount">Stacked diagonal imbalances that did not carry.</param>
public sealed record OrderflowMetrics(
    decimal TrappedVolume,
    decimal SweepDelta,
    double AbsorptionRatio,
    double VolumeRatio,
    int FailedImbalanceCount)
{
    public static OrderflowMetrics Empty { get; } = new(0m, 0m, 1d, 1d, 0);
}
```

- [ ] **Step 5: `OrderflowScorer` schreiben**

`src/StopHunt.Core/OrderflowScorer.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>
/// Grades a confirmed sweep from its footprint. The score never decides whether an event
/// exists — the geometry does that. It only decides how loudly the event is drawn.
/// </summary>
public sealed class OrderflowScorer
{
    private readonly StopHuntSettings _settings;

    public OrderflowScorer(StopHuntSettings settings)
        => _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public OrderflowMetrics ComputeMetrics(IReadOnlyList<Bar> bars, SweepGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(geometry);

        var window = WindowBars(bars, geometry);
        if (window.Count == 0)
            return OrderflowMetrics.Empty;

        var aggregated = AggregateLevels(window);
        var beyond = LevelsBeyondPool(aggregated, geometry);

        return new OrderflowMetrics(
            TrappedVolume: beyond.Sum(l => l.Volume),
            SweepDelta: beyond.Sum(l => l.Delta),
            AbsorptionRatio: Absorption(beyond, geometry.Side),
            VolumeRatio: VolumeRatio(bars, geometry, window),
            FailedImbalanceCount: CountFailedImbalances(aggregated, beyond, geometry.Side));
    }

    public double ComputeScore(OrderflowMetrics metrics, SweepGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(geometry);

        var weightSum = _settings.WeightDeltaDivergence + _settings.WeightAbsorption
                      + _settings.WeightVolumeSpike + _settings.WeightFailedImbalances
                      + _settings.WeightReclaimSpeed;

        if (weightSum <= 0d)
            return 0d;

        var weighted = _settings.WeightDeltaDivergence * DeltaDivergence(metrics, geometry.Side)
                     + _settings.WeightAbsorption * Normalise(metrics.AbsorptionRatio, _settings.AbsorptionRefRatio)
                     + _settings.WeightVolumeSpike * Normalise(metrics.VolumeRatio, _settings.VolumeSpikeRefRatio)
                     + _settings.WeightFailedImbalances * Ratio(metrics.FailedImbalanceCount, _settings.FailedImbalanceRef)
                     + _settings.WeightReclaimSpeed * ReclaimSpeed(geometry);

        // Divided by the weight sum so the 0-10 scale survives user-edited weights.
        return 10d * weighted / weightSum;
    }

    // ---- Metric helpers ----

    private static List<Bar> WindowBars(IReadOnlyList<Bar> bars, SweepGeometry geometry)
    {
        var from = Math.Max(0, geometry.ArmBarIndex);
        var to = Math.Min(bars.Count - 1, geometry.ConfirmBarIndex);

        return from > to ? [] : Enumerable.Range(from, to - from + 1).Select(i => bars[i]).ToList();
    }

    /// <summary>Collapses the window's footprints into one price map, so a sweep spanning
    /// several bars is judged on its combined activity at each price.</summary>
    private static List<PriceLevel> AggregateLevels(IReadOnlyList<Bar> window)
    {
        var byPrice = new SortedDictionary<decimal, (decimal Bid, decimal Ask)>();

        foreach (var level in window.SelectMany(b => b.Levels))
        {
            byPrice.TryGetValue(level.Price, out var acc);
            byPrice[level.Price] = (acc.Bid + level.BidVolume, acc.Ask + level.AskVolume);
        }

        return byPrice.Select(kv => new PriceLevel(kv.Key, kv.Value.Bid, kv.Value.Ask)).ToList();
    }

    private static List<PriceLevel> LevelsBeyondPool(
        IReadOnlyList<PriceLevel> aggregated, SweepGeometry geometry)
    {
        var poolPrice = geometry.Pool.Price;

        return geometry.Side == PoolSide.BuySide
            ? aggregated.Where(l => l.Price > poolPrice).ToList()
            : aggregated.Where(l => l.Price < poolPrice).ToList();
    }

    /// <summary>Extreme cell against the cells between it and the pool level. A bot refilling
    /// the level leaves an outsized cell right at the extreme with no price progress.</summary>
    private double Absorption(IReadOnlyList<PriceLevel> beyond, PoolSide side)
    {
        if (beyond.Count == 0)
            return 1d;

        // Ordered outward: the extreme first, then the cells retreating toward the pool.
        var outward = side == PoolSide.BuySide
            ? beyond.OrderByDescending(l => l.Price).ToList()
            : beyond.OrderBy(l => l.Price).ToList();

        var neighbours = outward.Skip(1).Take(_settings.AbsorptionNeighbourCells).ToList();
        if (neighbours.Count == 0)
            return 1d;

        var neighbourAverage = neighbours.Average(l => (double)l.Volume);

        return neighbourAverage <= 0d ? 1d : (double)outward[0].Volume / neighbourAverage;
    }

    /// <summary>Per-bar volume in the window against the average of the bars before it.
    /// Per-bar rather than total, so a slow sweep is not mistaken for a busy one.</summary>
    private double VolumeRatio(IReadOnlyList<Bar> bars, SweepGeometry geometry, IReadOnlyList<Bar> window)
    {
        var historyEnd = Math.Max(0, geometry.ArmBarIndex);
        var historyStart = Math.Max(0, historyEnd - _settings.VolumeAvgPeriod);
        var count = historyEnd - historyStart;

        if (count <= 0)
            return 1d;

        var average = Enumerable.Range(historyStart, count).Average(i => (double)bars[i].Volume);
        if (average <= 0d)
            return 1d;

        var windowPerBar = window.Average(b => (double)b.Volume);
        return windowPerBar / average;
    }

    /// <summary>Diagonal imbalances beyond the level. Buy side compares ask at a price to
    /// bid one tick below; sell side mirrors it.</summary>
    private int CountFailedImbalances(
        IReadOnlyList<PriceLevel> aggregated, IReadOnlyList<PriceLevel> beyond, PoolSide side)
    {
        if (beyond.Count == 0)
            return 0;

        var beyondPrices = beyond.Select(l => l.Price).ToHashSet();
        var count = 0;

        for (var i = 0; i < aggregated.Count; i++)
        {
            if (!beyondPrices.Contains(aggregated[i].Price))
                continue;

            if (side == PoolSide.BuySide)
            {
                if (i == 0) continue;
                if (aggregated[i].AskVolume >= (decimal)_settings.ImbalanceRatio * aggregated[i - 1].BidVolume
                    && aggregated[i].AskVolume > 0m)
                    count++;
            }
            else
            {
                if (i == aggregated.Count - 1) continue;
                if (aggregated[i].BidVolume >= (decimal)_settings.ImbalanceRatio * aggregated[i + 1].AskVolume
                    && aggregated[i].BidVolume > 0m)
                    count++;
            }
        }

        return count;
    }

    // ---- Score components, each 0-1 ----

    /// <summary>Only aggression in the trapping direction counts. On a buy-side sweep the
    /// aggressive buyers into the high were the stops; aggressive sellers up there mean
    /// something else was happening.</summary>
    private double DeltaDivergence(OrderflowMetrics metrics, PoolSide side)
    {
        if (metrics.TrappedVolume <= 0m)
            return 0d;

        var directional = side == PoolSide.BuySide ? (double)metrics.SweepDelta : -(double)metrics.SweepDelta;
        if (directional <= 0d)
            return 0d;

        var reference = (double)metrics.TrappedVolume * _settings.DeltaRefRatio;
        return reference <= 0d ? 0d : Math.Clamp(directional / reference, 0d, 1d);
    }

    private double ReclaimSpeed(SweepGeometry geometry)
    {
        // Penetration and reclaim in the same instant is as decisive as a reclaim gets.
        if (geometry.SecondsBeyond <= 0d)
            return 1d;

        return _settings.ReclaimSpeedRef <= 0d
            ? 0d
            : Math.Clamp(geometry.ReclaimSpeedTicksPerSec / _settings.ReclaimSpeedRef, 0d, 1d);
    }

    /// <summary>Maps a ratio where 1.0 means "no different from normal" onto 0-1.</summary>
    private static double Normalise(double value, double reference)
        => reference <= 1d ? 0d : Math.Clamp((value - 1d) / (reference - 1d), 0d, 1d);

    private static double Ratio(int value, int reference)
        => reference <= 0 ? 0d : Math.Clamp((double)value / reference, 0d, 1d);
}
```

- [ ] **Step 6: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter OrderflowScorerTests`
Expected: PASS, 20 Tests.

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "Add orderflow scorer

Delta divergence only counts aggression in the trapping direction: on a buy-side
sweep the aggressive buyers into the high were the stops, so aggressive selling
up there is not the same signal and scores zero.

Volume ratio measures per-bar volume rather than the window total, correcting the
spec formula - comparing a multi-bar sum to a per-bar average would make a slow
sweep look like a volume spike purely for lasting longer. Spec updated to match.

The score is divided by the sum of the weights so the 0-10 scale survives the
retuning the weights are expected to get."
```

---

### Task 12: `StopHuntEngine`

Die Verdrahtung. Danach ist die komplette Fachlogik fertig und mit synthetischen Bars nachweisbar — ohne dass ATAS je gestartet wurde.

**Files:**
- Create: `src/StopHunt.Core/SweepEvent.cs`
- Create: `src/StopHunt.Core/StopHuntEngine.cs`
- Create: `tests/StopHunt.Core.Tests/StopHuntEngineTests.cs`

**Interfaces:**
- Consumes: alles aus Tasks 2–11
- Produces:
  - `SweepEvent(SweepGeometry Geometry, OrderflowMetrics Orderflow, double Score)`
  - `StopHuntEngine(StopHuntSettings settings)` mit `void ProcessBar(IReadOnlyList<Bar> bars, int barIndex)`, `IReadOnlyList<LiquidityPool> Pools`, `IReadOnlyList<SweepEvent> Events`, `IReadOnlyList<ArmedSweep> ArmedSweeps`, `void Reset()`

- [ ] **Step 1: Failing tests schreiben**

`tests/StopHunt.Core.Tests/StopHuntEngineTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class StopHuntEngineTests
{
    private static StopHuntEngine Run(IReadOnlyList<Bar> bars, StopHuntSettings? settings = null)
    {
        var engine = new StopHuntEngine(settings ?? new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);
        return engine;
    }

    /// <summary>Two equal highs at 20000, a dip, then a sweep through to 20003 that
    /// reclaims below 19997.50 on the next bar. Footprint on the sweep bar shows
    /// aggressive buying into the high — the classic trapped-longs signature.</summary>
    private static IReadOnlyList<Bar> EqualHighsThenSweep()
        => BarBuilder.Create()
            .Bar(19990m, 19980m)
            .Bar(19992m, 19985m)
            .Bar(20000m, 19990m)            // 2: first high
            .Bar(19992m, 19985m)
            .Bar(19991m, 19984m)
            .Bar(20000m, 19990m)            // 5: second high, equal
            .Bar(19992m, 19985m)
            .Bar(19991m, 19984m)
            .Bar(19993m, 19986m)
            .Bar(20003m, 19995m)            // 9: sweeps through
                .WithLevels(
                    (20000.25m, 10m, 120m),
                    (20000.50m, 8m, 100m),
                    (20002.00m, 5m, 60m),
                    (20003.00m, 4m, 150m))
            .Bar(19999m, 19990m)            // 10: reclaims past the buffer
            .Build();

    [Fact]
    public void DetectsAFullStopHuntEndToEnd()
    {
        var engine = Run(EqualHighsThenSweep());

        var sweep = Assert.Single(engine.Events);
        Assert.Equal(PoolSide.BuySide, sweep.Geometry.Side);
        Assert.Equal(9, sweep.Geometry.ArmBarIndex);
        Assert.Equal(10, sweep.Geometry.ConfirmBarIndex);
    }

    [Fact]
    public void TheHuntedPoolIsTheEqualHighCluster()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.Equal(PoolType.EqualHighLow, engine.Events[0].Geometry.Pool.Type);
        Assert.Equal(20000m, engine.Events[0].Geometry.Pool.Price);
    }

    [Fact]
    public void TrappedBuyersProduceANonZeroScore()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.True(engine.Events[0].Score > 0d);
        Assert.True(engine.Events[0].Orderflow.TrappedVolume > 0m);
        Assert.True(engine.Events[0].Orderflow.SweepDelta > 0m);
    }

    [Fact]
    public void ScoreAlwaysLandsOnTheZeroToTenScale()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.InRange(engine.Events[0].Score, 0d, 10d);
    }

    [Fact]
    public void TheSweptPoolIsMarkedConsumed()
    {
        var engine = Run(EqualHighsThenSweep());

        var pool = engine.Events[0].Geometry.Pool;
        Assert.Equal(PoolState.Consumed, pool.State);
        Assert.Equal(9, pool.ConsumedBarIndex);
    }

    [Fact]
    public void APenetrationThatNeverReturnsIsABreakoutNotAHunt()
    {
        // Same setup, but price stays above the level past the return window.
        var builder = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19995m);

        for (var i = 0; i < 10; i++) builder.Bar(20010m, 20005m);

        var engine = Run(builder.Build());

        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
    }

    [Fact]
    public void ABreakoutStillConsumesTheLiquidity()
    {
        // The stops were taken either way; the reclaim only decides the label.
        var builder = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19995m);

        for (var i = 0; i < 10; i++) builder.Bar(20010m, 20005m);

        var engine = Run(builder.Build());

        Assert.Contains(engine.Pools, p => p.State == PoolState.Consumed);
    }

    [Fact]
    public void DisabledModulesProduceNoPoolsOfThatKind()
    {
        var settings = new StopHuntSettings
        {
            EnableSwingPools = false,
            EnableSessionPools = false,
            EnableReferenceLevels = false
        };

        var engine = Run(EqualHighsThenSweep(), settings);

        Assert.Empty(engine.Pools);
        Assert.Empty(engine.Events);
    }

    [Fact]
    public void PoolsCarryARefreshedStrength()
    {
        var engine = Run(EqualHighsThenSweep());

        Assert.All(engine.Pools, p => Assert.InRange(p.Strength, 0m, 10m));
    }

    [Fact]
    public void EveryPoolGetsAUniqueId()
    {
        var engine = Run(EqualHighsThenSweep());

        var ids = engine.Pools.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void MinScoreDoesNotSuppressEventRecording()
    {
        // MinScore is a display filter. Raising it must not change what was detected,
        // so lowering it again brings the events back without recalculating.
        var engine = Run(EqualHighsThenSweep(), new StopHuntSettings { MinScore = 10d });

        Assert.Single(engine.Events);
    }

    [Fact]
    public void ResetClearsPoolsAndEvents()
    {
        var engine = Run(EqualHighsThenSweep());

        engine.Reset();

        Assert.Empty(engine.Pools);
        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
    }

    [Fact]
    public void ReprocessingFromScratchAfterResetIsDeterministic()
    {
        var bars = EqualHighsThenSweep();
        var engine = Run(bars);
        var firstScore = engine.Events[0].Score;

        engine.Reset();
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        Assert.Single(engine.Events);
        Assert.Equal(firstScore, engine.Events[0].Score, precision: 9);
    }

    [Fact]
    public void BarsWithoutFootprintStillProduceAnEvent()
    {
        // Historical data without footprint must degrade to geometry, not vanish.
        var bars = BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m).Bar(19992m, 19985m).Bar(19991m, 19984m).Bar(19993m, 19986m)
            .Bar(20003m, 19995m)
            .Bar(19999m, 19990m)
            .Build();

        var engine = Run(bars);

        Assert.Single(engine.Events);
        Assert.Equal(0m, engine.Events[0].Orderflow.TrappedVolume);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter StopHuntEngineTests`
Expected: FAIL — `StopHuntEngine` existiert nicht.

- [ ] **Step 3: `SweepEvent` schreiben**

`src/StopHunt.Core/SweepEvent.cs`:

```csharp
namespace StopHunt.Core;

/// <summary>A confirmed stop hunt: geometry, what the footprint said, and the resulting grade.</summary>
public sealed record SweepEvent(SweepGeometry Geometry, OrderflowMetrics Orderflow, double Score)
{
    public LiquidityPool Pool => Geometry.Pool;
    public PoolSide Side => Geometry.Side;
    public int ArmBarIndex => Geometry.ArmBarIndex;
    public int ConfirmBarIndex => Geometry.ConfirmBarIndex;
    public decimal ExtremePrice => Geometry.ExtremePrice;
}
```

- [ ] **Step 4: `StopHuntEngine` schreiben**

`src/StopHunt.Core/StopHuntEngine.cs`:

```csharp
using StopHunt.Core.Detectors;

namespace StopHunt.Core;

/// <summary>
/// Wires the pipeline: detectors feed the registry, the registry feeds the tracker,
/// confirmed sweeps get scored. Holds no ATAS types, so the whole detection path can
/// be exercised against synthetic bars.
/// </summary>
public sealed class StopHuntEngine
{
    private readonly StopHuntSettings _settings;
    private readonly PoolRegistry _registry;
    private readonly SweepTracker _tracker;
    private readonly OrderflowScorer _scorer;

    private readonly SwingPoolDetector _swings;
    private readonly SessionPoolDetector _sessions;
    private readonly ReferenceLevelDetector _references;

    private readonly List<SweepEvent> _events = [];
    private int _nextPoolId;

    public StopHuntEngine(StopHuntSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        var clock = new SessionClock(_settings);
        _registry = new PoolRegistry(_settings);
        _tracker = new SweepTracker(_settings);
        _scorer = new OrderflowScorer(_settings);

        _swings = new SwingPoolDetector(_settings, NextPoolId);
        _sessions = new SessionPoolDetector(_settings, clock, NextPoolId);
        _references = new ReferenceLevelDetector(_settings, clock, NextPoolId);
    }

    public IReadOnlyList<LiquidityPool> Pools => _registry.AllPools;
    public IReadOnlyList<SweepEvent> Events => _events;
    public IReadOnlyList<ArmedSweep> ArmedSweeps => _tracker.ArmedSweeps;

    private int NextPoolId() => _nextPoolId++;

    public void Reset()
    {
        _registry.Reset();
        _tracker.Reset();
        _swings.Reset();
        _sessions.Reset();
        _references.Reset();
        _events.Clear();
        _nextPoolId = 0;
    }

    public void ProcessBar(IReadOnlyList<Bar> bars, int barIndex)
    {
        ArgumentNullException.ThrowIfNull(bars);

        if (barIndex < 0 || barIndex >= bars.Count)
            throw new ArgumentOutOfRangeException(nameof(barIndex));

        var bar = bars[barIndex];

        CollectPools(bars, barIndex, bar);

        // Touch counts, prominence, ageing and strength, before the tracker looks at the set.
        _registry.OnBar(bar, barIndex);

        var result = _tracker.OnBar(_registry.ActivePools, bar);

        // Penetration consumes the liquidity whether or not a reclaim follows.
        foreach (var pool in result.NewlyArmed)
            _registry.MarkConsumed(pool, barIndex);

        foreach (var geometry in result.Confirmed)
        {
            var metrics = _scorer.ComputeMetrics(bars, geometry);
            _events.Add(new SweepEvent(geometry, metrics, _scorer.ComputeScore(metrics, geometry)));
        }
    }

    private void CollectPools(IReadOnlyList<Bar> bars, int barIndex, Bar bar)
    {
        // Swing pools are published retroactively, anchored SwingStrength bars back. That
        // cannot miss a sweep: a confirmed swing high is strictly the highest of its window,
        // so the bars between the pivot and now never traded through it.
        if (_settings.EnableSwingPools)
            foreach (var pool in _swings.OnBar(bars, barIndex))
                _registry.Add(pool);

        if (_settings.EnableSessionPools)
            foreach (var pool in _sessions.OnBar(bar))
                _registry.Add(pool);

        if (_settings.EnableReferenceLevels)
            foreach (var pool in _references.OnBar(bar))
                _registry.Add(pool);
    }
}
```

- [ ] **Step 5: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter StopHuntEngineTests`
Expected: PASS, 14 Tests.

- [ ] **Step 6: Gesamte Suite laufen lassen**

Run: `dotnet test`
Expected: PASS. Ab hier ist die komplette Fachlogik nachgewiesen, ohne dass ATAS je gestartet wurde.

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "Wire the detection pipeline together in StopHuntEngine

Detectors feed the registry, the registry feeds the tracker, confirmed sweeps get
scored. The engine holds no ATAS types, so the full path from raw bars to a graded
event is covered by tests that never start the platform.

Swing pools are published retroactively, anchored SwingStrength bars back, which
cannot miss a sweep: a confirmed swing high is strictly the highest of its window,
so the bars between the pivot and now never traded through it."
```

---

### Task 13: ATAS-Settings-Properties

Ab hier wird ATAS berührt. **Vor dieser Aufgabe `docs/atas-api-notes.md` aus Task 1 lesen** — weichen die dort notierten Signaturen von denen unten ab, gelten die Notizen. Die Fachlogik ist davon nicht betroffen.

Jede Property ist ein dünner Durchgriff auf `StopHuntSettings`. Der Setter ruft `RecalculateValues()`, damit eine Änderung sofort im Chart greift statt erst nach einem Chart-Neuladen — das ist der Unterschied zwischen brauchbarem Kalibrieren und Frust.

**Files:**
- Delete: `src/StopHunt/ProbeIndicator.cs`
- Create: `src/StopHunt/StopHuntIndicator.cs`

**Interfaces:**
- Consumes: `StopHuntSettings` aus Task 3
- Produces: `StopHuntIndicator : Indicator` mit dem privaten Feld `_settings`, an das Task 14 den Engine anschließt.

- [ ] **Step 1: API-Notizen prüfen**

`docs/atas-api-notes.md` öffnen und die notierte Basisklassen-Signatur mit dem Code unten abgleichen. Abweichungen hier korrigieren, nicht in Core.

- [ ] **Step 2: Probe-Indikator entfernen**

`src/StopHunt/ProbeIndicator.cs` löschen. Er hat seinen Zweck erfüllt.

- [ ] **Step 3: Indikator-Klasse mit allen Properties schreiben**

`src/StopHunt/StopHuntIndicator.cs`:

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ATAS.Indicators;
using StopHunt.Core;

namespace StopHunt;

/// <summary>
/// Detects stop hunts: price trades through a liquidity pool, triggering the stops
/// resting there, and returns inside a time window.
///
/// Every tunable number is exposed here and nothing is hardcoded in the logic. The
/// score weights in particular are a reasoned guess rather than a truth, and are meant
/// to be retuned against live charts without a recompile.
/// </summary>
[DisplayName("Stop Hunt")]
[Category("Order Flow")]
public class StopHuntIndicator : Indicator
{
    private readonly StopHuntSettings _settings = new();

    public StopHuntIndicator() : base(true)
    {
        DenyToChangePanel = true;
        EnableCustomDrawing = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final);
        DrawAbovePrice = false;
    }

    // ===================== Modules =====================

    [Display(Name = "Swing / Equal Highs & Lows", GroupName = "Modules", Order = 10)]
    public bool EnableSwingPools
    {
        get => _settings.EnableSwingPools;
        set { _settings.EnableSwingPools = value; RecalculateValues(); }
    }

    [Display(Name = "Session Levels (ONH/ONL, IB, RTH)", GroupName = "Modules", Order = 20)]
    public bool EnableSessionPools
    {
        get => _settings.EnableSessionPools;
        set { _settings.EnableSessionPools = value; RecalculateValues(); }
    }

    [Display(Name = "Reference Levels (PDH/PDL/PDC, PWH/PWL)", GroupName = "Modules", Order = 30)]
    public bool EnableReferenceLevels
    {
        get => _settings.EnableReferenceLevels;
        set { _settings.EnableReferenceLevels = value; RecalculateValues(); }
    }

    // ===================== Pools =====================

    [Display(Name = "Swing Strength (bars)", GroupName = "Pools", Order = 100)]
    [Range(1, 50)]
    public int SwingStrength
    {
        get => _settings.SwingStrength;
        set { _settings.SwingStrength = value; RecalculateValues(); }
    }

    [Display(Name = "Equal Level Tolerance (ticks)", GroupName = "Pools", Order = 110)]
    [Range(0, 1000)]
    public int EqualLevelToleranceTicks
    {
        get => _settings.EqualLevelToleranceTicks;
        set { _settings.EqualLevelToleranceTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Merge Tolerance (ticks)", GroupName = "Pools", Order = 120)]
    [Range(0, 1000)]
    public int MergeToleranceTicks
    {
        get => _settings.MergeToleranceTicks;
        set { _settings.MergeToleranceTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Max Pool Age (bars)", GroupName = "Pools", Order = 130)]
    [Range(0, 100000)]
    public int MaxPoolAgeBars
    {
        get => _settings.MaxPoolAgeBars;
        set { _settings.MaxPoolAgeBars = value; RecalculateValues(); }
    }

    [Display(Name = "Age Reference (bars)", GroupName = "Pools", Order = 140)]
    [Range(1, 100000)]
    public int AgeRefBars
    {
        get => _settings.AgeRefBars;
        set { _settings.AgeRefBars = value; RecalculateValues(); }
    }

    [Display(Name = "Prominence Reference (ticks)", GroupName = "Pools", Order = 150)]
    [Range(1, 100000)]
    public int ProminenceRefTicks
    {
        get => _settings.ProminenceRefTicks;
        set { _settings.ProminenceRefTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Touch Bonus", GroupName = "Pools", Order = 160)]
    [Range(0, 5)]
    public decimal TouchBonus
    {
        get => _settings.TouchBonus;
        set { _settings.TouchBonus = value; RecalculateValues(); }
    }

    [Display(Name = "Max Touch Factor", GroupName = "Pools", Order = 170)]
    [Range(1, 10)]
    public decimal MaxTouchFactor
    {
        get => _settings.MaxTouchFactor;
        set { _settings.MaxTouchFactor = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Equal Highs/Lows", GroupName = "Pools", Order = 200)]
    [Range(0, 10)]
    public decimal WeightEqualHighLow
    {
        get => _settings.WeightEqualHighLow;
        set { _settings.WeightEqualHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Week High/Low", GroupName = "Pools", Order = 210)]
    [Range(0, 10)]
    public decimal WeightPrevWeekHighLow
    {
        get => _settings.WeightPrevWeekHighLow;
        set { _settings.WeightPrevWeekHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Overnight High/Low", GroupName = "Pools", Order = 220)]
    [Range(0, 10)]
    public decimal WeightOvernightHighLow
    {
        get => _settings.WeightOvernightHighLow;
        set { _settings.WeightOvernightHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Day High/Low", GroupName = "Pools", Order = 230)]
    [Range(0, 10)]
    public decimal WeightPrevDayHighLow
    {
        get => _settings.WeightPrevDayHighLow;
        set { _settings.WeightPrevDayHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: RTH High/Low", GroupName = "Pools", Order = 240)]
    [Range(0, 10)]
    public decimal WeightRthHighLow
    {
        get => _settings.WeightRthHighLow;
        set { _settings.WeightRthHighLow = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Initial Balance", GroupName = "Pools", Order = 250)]
    [Range(0, 10)]
    public decimal WeightInitialBalance
    {
        get => _settings.WeightInitialBalance;
        set { _settings.WeightInitialBalance = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Prev Day Close", GroupName = "Pools", Order = 260)]
    [Range(0, 10)]
    public decimal WeightPrevDayClose
    {
        get => _settings.WeightPrevDayClose;
        set { _settings.WeightPrevDayClose = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Single Swing", GroupName = "Pools", Order = 270)]
    [Range(0, 10)]
    public decimal WeightSingleSwing
    {
        get => _settings.WeightSingleSwing;
        set { _settings.WeightSingleSwing = value; RecalculateValues(); }
    }

    // ===================== Sessions =====================
    // Times are exchange time (CT). US and EU daylight saving switch on different
    // dates, so configuring in local time would silently shift twice a year.

    [Display(Name = "Overnight Start (CT)", GroupName = "Sessions", Order = 300)]
    public TimeSpan OvernightStart
    {
        get => _settings.OvernightStart;
        set { _settings.OvernightStart = value; RecalculateValues(); }
    }

    [Display(Name = "Overnight End (CT)", GroupName = "Sessions", Order = 310)]
    public TimeSpan OvernightEnd
    {
        get => _settings.OvernightEnd;
        set { _settings.OvernightEnd = value; RecalculateValues(); }
    }

    [Display(Name = "RTH Start (CT)", GroupName = "Sessions", Order = 320)]
    public TimeSpan RthStart
    {
        get => _settings.RthStart;
        set { _settings.RthStart = value; RecalculateValues(); }
    }

    [Display(Name = "RTH End (CT)", GroupName = "Sessions", Order = 330)]
    public TimeSpan RthEnd
    {
        get => _settings.RthEnd;
        set { _settings.RthEnd = value; RecalculateValues(); }
    }

    [Display(Name = "Initial Balance (minutes)", GroupName = "Sessions", Order = 340)]
    [Range(1, 1440)]
    public int InitialBalanceMinutes
    {
        get => _settings.InitialBalanceMinutes;
        set { _settings.InitialBalanceMinutes = value; RecalculateValues(); }
    }

    [Display(Name = "Time Zone Offset (minutes)", GroupName = "Sessions", Order = 350)]
    [Range(-1440, 1440)]
    public int SessionTimeZoneOffsetMinutes
    {
        get => _settings.SessionTimeZoneOffsetMinutes;
        set { _settings.SessionTimeZoneOffsetMinutes = value; RecalculateValues(); }
    }

    [Display(Name = "Reference Levels Include Globex", GroupName = "Sessions", Order = 360)]
    public bool UseFullSessionReferenceLevels
    {
        get => _settings.UseFullSessionReferenceLevels;
        set { _settings.UseFullSessionReferenceLevels = value; RecalculateValues(); }
    }

    // ===================== Sweep =====================

    [Display(Name = "Min Penetration (ticks)", GroupName = "Sweep", Order = 400)]
    [Range(1, 1000)]
    public int MinPenetrationTicks
    {
        get => _settings.MinPenetrationTicks;
        set { _settings.MinPenetrationTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Reclaim Buffer (ticks)", GroupName = "Sweep", Order = 410)]
    [Range(0, 1000)]
    public int ReclaimBufferTicks
    {
        get => _settings.ReclaimBufferTicks;
        set { _settings.ReclaimBufferTicks = value; RecalculateValues(); }
    }

    [Display(Name = "Return Window (seconds)", GroupName = "Sweep", Order = 420)]
    [Range(1, 86400)]
    public int ReturnWindowSeconds
    {
        get => _settings.ReturnWindowSeconds;
        set { _settings.ReturnWindowSeconds = value; RecalculateValues(); }
    }

    [Display(Name = "Max Return Bars (0 = off)", GroupName = "Sweep", Order = 430)]
    [Range(0, 10000)]
    public int MaxReturnBars
    {
        get => _settings.MaxReturnBars;
        set { _settings.MaxReturnBars = value; RecalculateValues(); }
    }

    // ===================== Score =====================

    [Display(Name = "Weight: Delta Divergence", GroupName = "Score", Order = 500)]
    [Range(0, 1)]
    public double WeightDeltaDivergence
    {
        get => _settings.WeightDeltaDivergence;
        set { _settings.WeightDeltaDivergence = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Absorption", GroupName = "Score", Order = 510)]
    [Range(0, 1)]
    public double WeightAbsorption
    {
        get => _settings.WeightAbsorption;
        set { _settings.WeightAbsorption = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Volume Spike", GroupName = "Score", Order = 520)]
    [Range(0, 1)]
    public double WeightVolumeSpike
    {
        get => _settings.WeightVolumeSpike;
        set { _settings.WeightVolumeSpike = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Failed Imbalances", GroupName = "Score", Order = 530)]
    [Range(0, 1)]
    public double WeightFailedImbalances
    {
        get => _settings.WeightFailedImbalances;
        set { _settings.WeightFailedImbalances = value; RecalculateValues(); }
    }

    [Display(Name = "Weight: Reclaim Speed", GroupName = "Score", Order = 540)]
    [Range(0, 1)]
    public double WeightReclaimSpeed
    {
        get => _settings.WeightReclaimSpeed;
        set { _settings.WeightReclaimSpeed = value; RecalculateValues(); }
    }

    [Display(Name = "Delta Reference Ratio", GroupName = "Score", Order = 550)]
    [Range(0.01, 10)]
    public double DeltaRefRatio
    {
        get => _settings.DeltaRefRatio;
        set { _settings.DeltaRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Absorption Reference Ratio", GroupName = "Score", Order = 560)]
    [Range(1.01, 100)]
    public double AbsorptionRefRatio
    {
        get => _settings.AbsorptionRefRatio;
        set { _settings.AbsorptionRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Absorption Neighbour Cells", GroupName = "Score", Order = 570)]
    [Range(1, 50)]
    public int AbsorptionNeighbourCells
    {
        get => _settings.AbsorptionNeighbourCells;
        set { _settings.AbsorptionNeighbourCells = value; RecalculateValues(); }
    }

    [Display(Name = "Volume Spike Reference Ratio", GroupName = "Score", Order = 580)]
    [Range(1.01, 100)]
    public double VolumeSpikeRefRatio
    {
        get => _settings.VolumeSpikeRefRatio;
        set { _settings.VolumeSpikeRefRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Volume Average Period (bars)", GroupName = "Score", Order = 590)]
    [Range(1, 1000)]
    public int VolumeAvgPeriod
    {
        get => _settings.VolumeAvgPeriod;
        set { _settings.VolumeAvgPeriod = value; RecalculateValues(); }
    }

    [Display(Name = "Imbalance Ratio", GroupName = "Score", Order = 600)]
    [Range(1, 100)]
    public double ImbalanceRatio
    {
        get => _settings.ImbalanceRatio;
        set { _settings.ImbalanceRatio = value; RecalculateValues(); }
    }

    [Display(Name = "Failed Imbalance Reference", GroupName = "Score", Order = 610)]
    [Range(1, 100)]
    public int FailedImbalanceRef
    {
        get => _settings.FailedImbalanceRef;
        set { _settings.FailedImbalanceRef = value; RecalculateValues(); }
    }

    [Display(Name = "Reclaim Speed Reference (ticks/s)", GroupName = "Score", Order = 620)]
    [Range(0.01, 1000)]
    public double ReclaimSpeedRef
    {
        get => _settings.ReclaimSpeedRef;
        set { _settings.ReclaimSpeedRef = value; RecalculateValues(); }
    }

    [Display(Name = "Min Score to Display (0 = show all)", GroupName = "Score", Order = 630)]
    [Range(0, 10)]
    public double MinScore
    {
        get => _settings.MinScore;
        set { _settings.MinScore = value; RedrawChart(); }
    }

    // ===================== Display =====================

    [Display(Name = "Show Pool Lines", GroupName = "Display", Order = 700)]
    public bool ShowPoolLines
    {
        get => _settings.ShowPoolLines;
        set { _settings.ShowPoolLines = value; RedrawChart(); }
    }

    [Display(Name = "Show Sweep Zones", GroupName = "Display", Order = 710)]
    public bool ShowSweepZones
    {
        get => _settings.ShowSweepZones;
        set { _settings.ShowSweepZones = value; RedrawChart(); }
    }

    [Display(Name = "Show Markers", GroupName = "Display", Order = 720)]
    public bool ShowMarkers
    {
        get => _settings.ShowMarkers;
        set { _settings.ShowMarkers = value; RedrawChart(); }
    }

    [Display(Name = "Show Armed Markers", GroupName = "Display", Order = 730)]
    public bool ShowArmedMarkers
    {
        get => _settings.ShowArmedMarkers;
        set { _settings.ShowArmedMarkers = value; RedrawChart(); }
    }

    [Display(Name = "Show Score Label", GroupName = "Display", Order = 740)]
    public bool ShowScoreLabel
    {
        get => _settings.ShowScoreLabel;
        set { _settings.ShowScoreLabel = value; RedrawChart(); }
    }

    [Display(Name = "Consumed Pool Visible Bars", GroupName = "Display", Order = 750)]
    [Range(0, 10000)]
    public int ConsumedPoolVisibleBars
    {
        get => _settings.ConsumedPoolVisibleBars;
        set { _settings.ConsumedPoolVisibleBars = value; RecalculateValues(); }
    }

    [Display(Name = "Pool Line Min Width", GroupName = "Display", Order = 760)]
    [Range(1, 10)]
    public int PoolLineMinWidth
    {
        get => _settings.PoolLineMinWidth;
        set { _settings.PoolLineMinWidth = value; RedrawChart(); }
    }

    [Display(Name = "Pool Line Max Width", GroupName = "Display", Order = 770)]
    [Range(1, 20)]
    public int PoolLineMaxWidth
    {
        get => _settings.PoolLineMaxWidth;
        set { _settings.PoolLineMaxWidth = value; RedrawChart(); }
    }

    [Display(Name = "Buy-Side Colour", GroupName = "Display", Order = 780)]
    public System.Windows.Media.Color BuySideColor { get; set; } = System.Windows.Media.Colors.OrangeRed;

    [Display(Name = "Sell-Side Colour", GroupName = "Display", Order = 790)]
    public System.Windows.Media.Color SellSideColor { get; set; } = System.Windows.Media.Colors.DodgerBlue;

    protected override void OnCalculate(int bar, decimal value)
    {
        // Wired up in Task 14.
    }
}
```

**Hinweis zu `MinScore` und den Sichtbarkeits-Schaltern:** Sie rufen `RedrawChart()` statt `RecalculateValues()`. `MinScore` ist ein reiner Anzeigefilter — die Events bleiben aufgezeichnet, nur die Renderer überspringen sie. Eine volle Neuberechnung wäre verschwendete Rechenzeit und würde beim Zurückdrehen des Filters unnötig alles neu erzeugen. Existiert `RedrawChart()` in dieser ATAS-Version nicht (Notizen aus Task 1 prüfen), stattdessen `RecalculateValues()` verwenden.

- [ ] **Step 4: Bauen**

Run: `dotnet build`
Expected: Build erfolgreich, keine Warnungen.

Schlägt es fehl, weil `RedrawChart`, `DrawAbovePrice` oder der `Color`-Typ anders heißen: die Notizen aus Task 1 konsultieren und hier anpassen. **Nicht** die Core-Logik ändern.

- [ ] **Step 5: Kerntests laufen lassen**

Run: `dotnet test`
Expected: PASS — unverändert, diese Aufgabe berührt Core nicht.

- [ ] **Step 6: Commit**

```bash
git add -A
git commit -m "Expose every tunable parameter in the ATAS settings dialog

Each property is a pass-through to StopHuntSettings whose setter triggers a
recalculation, so a change takes effect without reloading the chart. That is the
difference between calibrating comfortably and giving up on it.

Display-only settings call RedrawChart instead: MinScore in particular is a
filter over recorded events, so re-running detection to hide a marker would be
wasted work.

Removes the probe indicator, which has served its purpose."
```

---

### Task 14: `OnCalculate`-Adapter

Übersetzt `IndicatorCandle` in `Core.Bar` und treibt den Engine.

**Die Entscheidung, die hier fällt.** ATAS ruft `OnCalculate` für die laufende Bar bei jedem Tick erneut auf. Würde der Engine diese Bar jedes Mal verarbeiten, zählte er Berührungen mehrfach und feuerte Events wiederholt. Der Engine verarbeitet deshalb **nur abgeschlossene Bars**.

Damit die vereinbarte Zweistufigkeit trotzdem in Echtzeit funktioniert, bekommt der Engine eine **zustandsfreie Vorschau**: `GetProvisionalArmed` prüft die laufende Bar gegen die aktiven Pools, ohne irgendetwas zu verändern. Ergebnis:

- **Armed** erscheint sofort beim Durchstich, intrabar — die Frühwarnung, wie besprochen.
- **Confirmed** erscheint beim Schluss der Bar, die den Reclaim vollzieht.

Ein voll intrabar bestätigtes Signal hätte einen Snapshot-und-Rollback des gesamten Engine-Zustands je Tick erfordert. Das ist die einzige spürbare Abweichung von der Spec und bewusst gewählt.

**Files:**
- Modify: `src/StopHunt.Core/StopHuntEngine.cs` (Vorschau ergänzen)
- Modify: `src/StopHunt/StopHuntIndicator.cs` (`OnCalculate`, Bar-Konvertierung)
- Create: `tests/StopHunt.Core.Tests/ProvisionalArmedTests.cs`

**Interfaces:**
- Consumes: `StopHuntEngine`, `Bar`, `PriceLevel`, ATAS `IndicatorCandle`
- Produces: `IReadOnlyList<LiquidityPool> StopHuntEngine.GetProvisionalArmed(Bar formingBar)` und einen lauffähigen Indikator, dessen `_engine` von Task 15 gezeichnet wird.

- [ ] **Step 1: Failing tests für die Vorschau schreiben**

`tests/StopHunt.Core.Tests/ProvisionalArmedTests.cs`:

```csharp
using StopHunt.Core;
using Xunit;

namespace StopHunt.Core.Tests;

public class ProvisionalArmedTests
{
    /// <summary>Two equal highs at 20000 with padding, no sweep yet.</summary>
    private static IReadOnlyList<Bar> EqualHighs()
        => BarBuilder.Create()
            .Bar(19990m, 19980m).Bar(19992m, 19985m)
            .Bar(20000m, 19990m)
            .Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Bar(20000m, 19990m)
            .Bar(19992m, 19985m).Bar(19991m, 19984m)
            .Build();

    private static StopHuntEngine EngineWithPools()
    {
        var bars = EqualHighs();
        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);
        return engine;
    }

    private static Bar FormingBar(decimal high, decimal low)
        => new(99, new DateTime(2026, 1, 5, 1, 0, 0, DateTimeKind.Utc),
               new DateTime(2026, 1, 5, 1, 1, 0, DateTimeKind.Utc),
               (high + low) / 2m, high, low, (high + low) / 2m, 100m, []);

    [Fact]
    public void ReportsAPoolThePriceIsCurrentlyThrough()
    {
        var engine = EngineWithPools();

        var armed = engine.GetProvisionalArmed(FormingBar(20003m, 19995m));

        Assert.Single(armed);
        Assert.Equal(20000m, armed[0].Price);
    }

    [Fact]
    public void ReportsNothingWhilePriceStaysBelowTheLevel()
    {
        var engine = EngineWithPools();

        Assert.Empty(engine.GetProvisionalArmed(FormingBar(19999m, 19990m)));
    }

    [Fact]
    public void RespectsTheMinimumPenetration()
    {
        var engine = EngineWithPools();

        // 0.25 above the level is one tick, below the 2-tick minimum.
        Assert.Empty(engine.GetProvisionalArmed(FormingBar(20000.25m, 19995m)));
        Assert.Single(engine.GetProvisionalArmed(FormingBar(20000.50m, 19995m)));
    }

    [Fact]
    public void ThePreviewChangesNoState()
    {
        // The whole point: this runs on every tick, so it must be free of side effects.
        var engine = EngineWithPools();
        var poolsBefore = engine.Pools.Select(p => (p.Id, p.State, p.TouchCount)).ToList();

        engine.GetProvisionalArmed(FormingBar(20003m, 19995m));
        engine.GetProvisionalArmed(FormingBar(20005m, 19995m));

        Assert.Empty(engine.Events);
        Assert.Empty(engine.ArmedSweeps);
        Assert.Equal(poolsBefore, engine.Pools.Select(p => (p.Id, p.State, p.TouchCount)).ToList());
    }

    [Fact]
    public void DoesNotReportPoolsAlreadyBeingTracked()
    {
        // Once the real tracker has armed a pool, the preview must not draw a second marker.
        var bars = EqualHighs().ToList();
        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        // High pierces the level; the low stays above the reclaim buffer (19997.50), so
        // the sweep is still armed rather than already confirmed.
        var sweepBar = new Bar(bars.Count, bars[^1].CloseTimeUtc, bars[^1].CloseTimeUtc.AddMinutes(1),
                               20001m, 20003m, 19999m, 20002m, 100m, []);
        bars.Add(sweepBar);
        engine.ProcessBar(bars, bars.Count - 1);

        Assert.Empty(engine.GetProvisionalArmed(FormingBar(20004m, 19995m)));
    }

    [Fact]
    public void MirrorsOnTheSellSide()
    {
        var bars = BarBuilder.Create()
            .Bar(20010m, 20000m).Bar(20008m, 19998m)
            .Bar(20005m, 19990m)
            .Bar(20008m, 19998m).Bar(20009m, 19999m)
            .Bar(20005m, 19990m)
            .Bar(20008m, 19998m).Bar(20009m, 19999m)
            .Build();

        var engine = new StopHuntEngine(new StopHuntSettings());
        for (var i = 0; i < bars.Count; i++) engine.ProcessBar(bars, i);

        var armed = engine.GetProvisionalArmed(FormingBar(20000m, 19989m));

        Assert.Single(armed);
        Assert.Equal(PoolSide.SellSide, armed[0].Side);
    }
}
```

- [ ] **Step 2: Tests laufen lassen, Fehlschlag bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter ProvisionalArmedTests`
Expected: FAIL — `GetProvisionalArmed` existiert nicht.

- [ ] **Step 3: Vorschau im Engine ergänzen**

In `src/StopHunt.Core/StopHuntEngine.cs` diese Methode hinzufügen:

```csharp
    /// <summary>
    /// Which pools the still-forming bar is currently trading through. Pure: it changes
    /// nothing, because ATAS calls into the indicator on every tick and the engine must
    /// only ever consume a bar once it is closed.
    ///
    /// This is what makes the armed stage a real-time early warning rather than something
    /// that appears a bar late.
    /// </summary>
    public IReadOnlyList<LiquidityPool> GetProvisionalArmed(Bar formingBar)
    {
        ArgumentNullException.ThrowIfNull(formingBar);

        var minPenetration = _settings.TicksToPrice(_settings.MinPenetrationTicks);
        var alreadyTracked = _tracker.ArmedSweeps.Select(a => a.Pool.Id).ToHashSet();

        return _registry.ActivePools
            .Where(pool => !alreadyTracked.Contains(pool.Id))
            .Where(pool => pool.Side == PoolSide.BuySide
                ? formingBar.High >= pool.Price + minPenetration
                : formingBar.Low <= pool.Price - minPenetration)
            .ToList();
    }
```

- [ ] **Step 4: Tests laufen lassen und grün bestätigen**

Run: `dotnet test tests/StopHunt.Core.Tests --filter ProvisionalArmedTests`
Expected: PASS, 6 Tests.

- [ ] **Step 5: `OnCalculate` im Indikator implementieren**

In `src/StopHunt/StopHuntIndicator.cs` die Felder und den Platzhalter-`OnCalculate` ersetzen:

```csharp
    private readonly StopHuntSettings _settings = new();
    private readonly List<Core.Bar> _bars = [];

    private StopHuntEngine _engine = null!;
    private int _processedUpTo = -1;

    /// <summary>Pools the forming bar is trading through right now. Rebuilt every tick,
    /// read by the renderer for the dimmed armed markers.</summary>
    private IReadOnlyList<LiquidityPool> _provisionalArmed = [];
```

```csharp
    protected override void OnInitialize()
    {
        ResetState();
    }

    private void ResetState()
    {
        _settings.TickSize = InstrumentInfo?.TickSize ?? 0.25m;
        _engine = new StopHuntEngine(_settings);
        _bars.Clear();
        _processedUpTo = -1;
        _provisionalArmed = [];
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        // Bar 0 arriving again means ATAS restarted the calculation (settings changed,
        // history reloaded). Everything downstream must start from a clean slate.
        if (bar == 0)
            ResetState();

        SyncBars(bar);

        // Only closed bars are fed to the engine. ATAS re-invokes this for the forming
        // bar on every tick, and consuming it repeatedly would double-count touches and
        // re-fire events.
        while (_processedUpTo < bar - 1)
        {
            _processedUpTo++;
            _engine.ProcessBar(_bars, _processedUpTo);
        }

        _provisionalArmed = _engine.GetProvisionalArmed(_bars[bar]);
    }

    /// <summary>Keeps the POCO bar list in step with the chart, refreshing the forming bar
    /// in place as it develops.</summary>
    private void SyncBars(int bar)
    {
        while (_bars.Count <= bar)
            _bars.Add(ToBar(_bars.Count));

        _bars[bar] = ToBar(bar);
    }

    /// <summary>The single point in the project where an ATAS type becomes a domain type.</summary>
    private Core.Bar ToBar(int index)
    {
        var candle = GetCandle(index);

        var levels = candle.GetAllPriceLevels()
            .Select(level => new PriceLevel(level.Price, level.Bid, level.Ask))
            .OrderBy(level => level.Price)
            .ToList();

        return new Core.Bar(
            Index: index,
            OpenTimeUtc: ToUtc(candle.Time),
            CloseTimeUtc: ToUtc(candle.LastTime),
            Open: candle.Open,
            High: candle.High,
            Low: candle.Low,
            Close: candle.Close,
            Volume: candle.Volume,
            Levels: levels);
    }

    /// <summary>Session logic works in UTC and converts to exchange time itself, so
    /// timestamps must arrive as genuine UTC rather than unlabelled local time.</summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
```

- [ ] **Step 6: Zeitstempel gegen die API-Notizen prüfen**

`docs/atas-api-notes.md` aufschlagen und klären, ob `IndicatorCandle.Time` und `LastTime` UTC oder Chart-Zeit liefern und ob `PriceVolumeInfo` die Volumina wirklich als `Bid`/`Ask` benennt.

**Das ist der wichtigste Prüfpunkt der Aufgabe.** Liefert ATAS Chart-Zeit statt UTC, verschieben sich sämtliche Session-Grenzen — die Overnight-Range wäre systematisch falsch und der Fehler fiele erst bei der Sichtprüfung im Chart auf. Stimmt es nicht, `ToUtc` entsprechend korrigieren, nicht die `SessionClock`.

- [ ] **Step 7: Bauen und Tests laufen lassen**

Run: `dotnet build`
Expected: Build erfolgreich.

Run: `dotnet test`
Expected: PASS, alle Tests.

- [ ] **Step 8: Commit**

```bash
git add -A
git commit -m "Feed the engine from OnCalculate

ATAS re-invokes OnCalculate for the forming bar on every tick, so the engine only
ever consumes closed bars - otherwise touches would be counted repeatedly and
events would re-fire.

To keep the armed stage a real-time early warning rather than something that shows
up a bar late, the engine gained GetProvisionalArmed: a pure check of the forming
bar against the active pools that mutates nothing. Confirmation still happens on
bar close; full intrabar confirmation would need a snapshot and rollback of the
whole engine state on every tick."
```

---

### Task 15: Rendering

Pool-Linien, Sweep-Zonen und Marker. Die Renderer bekommen Koordinaten-Umrechner als Delegates statt der ATAS-Chart-Objekte — dadurch bleiben sie kurz, lesbar und unabhängig davon, wie ATAS Bars auf Pixel abbildet.

**Vor dieser Aufgabe `docs/atas-api-notes.md` lesen.** Die Zeichen-Methoden von `RenderContext` sind der Teil der API, bei dem die Namen am ehesten abweichen.

**Files:**
- Create: `src/StopHunt/Rendering/RenderScope.cs`
- Create: `src/StopHunt/Rendering/PoolLineRenderer.cs`
- Create: `src/StopHunt/Rendering/SweepRenderer.cs`
- Modify: `src/StopHunt/StopHuntIndicator.cs` (`OnRender`)

**Interfaces:**
- Consumes: `LiquidityPool`, `SweepEvent`, `StopHuntSettings`, ATAS `RenderContext`
- Produces: `PoolLineRenderer.Draw(...)` und `SweepRenderer.Draw(...)`, beide vom `OnRender` des Indikators aufgerufen.

- [ ] **Step 1: `RenderScope` schreiben**

`src/StopHunt/Rendering/RenderScope.cs`:

```csharp
using System.Drawing;

namespace StopHunt.Rendering;

/// <summary>
/// What the renderers need to know about the visible chart, expressed without ATAS types.
/// Coordinate conversion arrives as delegates so the drawing code stays independent of
/// how the platform maps bars and prices onto pixels.
/// </summary>
internal sealed record RenderScope(
    int FirstVisibleBar,
    int LastVisibleBar,
    Func<int, int> XOfBar,
    Func<decimal, int> YOfPrice)
{
    /// <summary>Clamps a bar index into the visible range so a line that starts off-screen
    /// still reaches the edge instead of being dropped.</summary>
    public int ClampedX(int bar)
        => XOfBar(Math.Clamp(bar, FirstVisibleBar, LastVisibleBar));

    public bool IsVisible(int fromBar, int toBar)
        => toBar >= FirstVisibleBar && fromBar <= LastVisibleBar;

    public static Color WithAlpha(Color color, int alpha)
        => Color.FromArgb(Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);
}
```

- [ ] **Step 2: `PoolLineRenderer` schreiben**

`src/StopHunt/Rendering/PoolLineRenderer.cs`:

```csharp
using System.Drawing;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;

namespace StopHunt.Rendering;

/// <summary>
/// Draws one horizontal line per pool from the bar that formed it.
///
/// Opacity and thickness follow strength, so strong pools read at a glance and weak ones
/// stay in the background. Consumed pools are kept on the chart, dashed and faded, rather
/// than removed - the point is to see that liquidity was harvested there.
/// </summary>
internal static class PoolLineRenderer
{
    private const int MinAlpha = 60;
    private const int MaxAlpha = 235;
    private const int ConsumedAlpha = 55;

    public static void Draw(
        RenderContext context,
        RenderScope scope,
        IReadOnlyList<LiquidityPool> pools,
        StopHuntSettings settings,
        Color buySide,
        Color sellSide)
    {
        foreach (var pool in pools)
        {
            var lastBar = pool.State == PoolState.Consumed
                ? pool.ConsumedBarIndex + settings.ConsumedPoolVisibleBars
                : scope.LastVisibleBar;

            if (!scope.IsVisible(pool.CreatedBarIndex, lastBar))
                continue;

            var baseColor = pool.Side == PoolSide.BuySide ? buySide : sellSide;
            var strength = (double)Math.Clamp(pool.Strength, 0m, 10m) / 10d;

            var color = pool.State == PoolState.Consumed
                ? RenderScope.WithAlpha(Color.Gray, ConsumedAlpha)
                : RenderScope.WithAlpha(baseColor, (int)(MinAlpha + strength * (MaxAlpha - MinAlpha)));

            var width = settings.PoolLineMinWidth
                        + (int)Math.Round(strength * (settings.PoolLineMaxWidth - settings.PoolLineMinWidth));

            using var pen = new RenderPen(color, Math.Max(1, width))
            {
                DashStyle = pool.State == PoolState.Consumed
                    ? System.Drawing.Drawing2D.DashStyle.Dash
                    : System.Drawing.Drawing2D.DashStyle.Solid
            };

            var y = scope.YOfPrice(pool.Price);
            context.DrawLine(pen, scope.ClampedX(pool.CreatedBarIndex), y, scope.ClampedX(lastBar), y);
        }
    }
}
```

- [ ] **Step 3: `SweepRenderer` schreiben**

`src/StopHunt/Rendering/SweepRenderer.cs`:

```csharp
using System.Drawing;
using OFT.Rendering.Context;
using OFT.Rendering.Tools;
using StopHunt.Core;

namespace StopHunt.Rendering;

/// <summary>
/// Draws the harvest zone and the confirmation marker for each sweep, plus dimmed
/// hollow markers for penetrations that are still running.
/// </summary>
internal static class SweepRenderer
{
    private const int ZoneAlpha = 45;
    private const int ArmedAlpha = 90;
    private const int MarkerHalfWidth = 6;
    private const int MarkerHeight = 10;
    private const int MarkerGap = 4;

    public static void Draw(
        RenderContext context,
        RenderScope scope,
        IReadOnlyList<SweepEvent> events,
        IReadOnlyList<LiquidityPool> provisionalArmed,
        StopHuntSettings settings,
        Color buySide,
        Color sellSide)
    {
        foreach (var sweep in events)
        {
            // MinScore is a display filter only: the event stays recorded, so lowering
            // the filter again brings it back without recalculating anything.
            if (sweep.Score < settings.MinScore)
                continue;

            if (!scope.IsVisible(sweep.ArmBarIndex, sweep.ConfirmBarIndex))
                continue;

            var color = sweep.Side == PoolSide.BuySide ? buySide : sellSide;

            if (settings.ShowSweepZones)
                DrawZone(context, scope, sweep, color);

            if (settings.ShowMarkers)
                DrawMarker(context, scope, sweep, color, settings);
        }

        if (!settings.ShowArmedMarkers)
            return;

        foreach (var pool in provisionalArmed)
        {
            var color = pool.Side == PoolSide.BuySide ? buySide : sellSide;
            DrawArmedMarker(context, scope, pool, color);
        }
    }

    /// <summary>The rectangle from the pool level out to the extreme of the penetration:
    /// the area in which the stops were collected.</summary>
    private static void DrawZone(RenderContext context, RenderScope scope, SweepEvent sweep, Color color)
    {
        var left = scope.ClampedX(sweep.ArmBarIndex);
        var right = scope.ClampedX(sweep.ConfirmBarIndex);
        var yLevel = scope.YOfPrice(sweep.Pool.Price);
        var yExtreme = scope.YOfPrice(sweep.ExtremePrice);

        var rect = Rectangle.FromLTRB(
            Math.Min(left, right),
            Math.Min(yLevel, yExtreme),
            Math.Max(left, right) + 1,
            Math.Max(yLevel, yExtreme) + 1);

        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        context.FillRectangle(RenderScope.WithAlpha(color, ZoneAlpha), rect);
    }

    private static void DrawMarker(
        RenderContext context, RenderScope scope, SweepEvent sweep, Color color, StopHuntSettings settings)
    {
        var x = scope.ClampedX(sweep.ConfirmBarIndex);
        var y = scope.YOfPrice(sweep.Pool.Price);
        var pointsDown = sweep.Side == PoolSide.BuySide;

        // Intensity tracks the score, so a weak hunt whispers and a strong one shouts.
        var alpha = 80 + (int)(Math.Clamp(sweep.Score, 0d, 10d) / 10d * 175d);
        context.FillPolygon(RenderScope.WithAlpha(color, alpha), Triangle(x, y, pointsDown));

        if (!settings.ShowScoreLabel)
            return;

        var labelY = pointsDown ? y + MarkerHeight + MarkerGap : y - MarkerHeight - MarkerGap - 12;
        using var font = new RenderFont("Arial", 9);
        context.DrawString(sweep.Score.ToString("0.#"), font, color, x - MarkerHalfWidth, labelY);
    }

    /// <summary>Hollow and dimmed: this penetration has not returned yet and may turn out
    /// to be a genuine breakout, in which case the marker disappears again.</summary>
    private static void DrawArmedMarker(
        RenderContext context, RenderScope scope, LiquidityPool pool, Color color)
    {
        var x = scope.ClampedX(scope.LastVisibleBar);
        var y = scope.YOfPrice(pool.Price);

        using var pen = new RenderPen(RenderScope.WithAlpha(color, ArmedAlpha), 1);
        context.DrawPolygon(pen, Triangle(x, y, pool.Side == PoolSide.BuySide));
    }

    private static Point[] Triangle(int x, int y, bool pointsDown)
    {
        var tip = pointsDown ? y + MarkerHeight : y - MarkerHeight;
        var baseY = pointsDown ? y + MarkerGap : y - MarkerGap;

        return
        [
            new Point(x, tip),
            new Point(x - MarkerHalfWidth, baseY),
            new Point(x + MarkerHalfWidth, baseY)
        ];
    }
}
```

- [ ] **Step 4: `OnRender` im Indikator verdrahten**

In `src/StopHunt/StopHuntIndicator.cs` ergänzen:

```csharp
    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        if (ChartInfo is null || Container is null || _bars.Count == 0)
            return;

        // Verified on a live NQ chart, not assumed. ChartInfo has no GetYByPrice at all, and
        // the indicator's own Container.GetYByValue maps a value inside the indicator's private
        // panel scale — which is empty here, because this indicator declares no data series, so
        // every line landed at the top of the chart. Price-panel overlays must go through
        // PriceChartContainer. The bool second argument made no visible difference on a linear
        // price axis (both true and false landed exactly on the close); it presumably selects
        // linear versus logarithmic scaling, so pass false.
        var priceContainer = ChartInfo.PriceChartContainer;

        var scope = new Rendering.RenderScope(
            FirstVisibleBar: Math.Max(0, FirstVisibleBarNumber),
            LastVisibleBar: Math.Min(_bars.Count - 1, LastVisibleBarNumber),
            XOfBar: priceContainer.GetXByBarNumber,
            YOfPrice: price => priceContainer.GetYByPrice(price, false));

        if (scope.FirstVisibleBar > scope.LastVisibleBar)
            return;

        var buySide = ToDrawingColor(BuySideColor);
        var sellSide = ToDrawingColor(SellSideColor);

        if (_settings.ShowPoolLines)
            Rendering.PoolLineRenderer.Draw(context, scope, _engine.Pools, _settings, buySide, sellSide);

        Rendering.SweepRenderer.Draw(
            context, scope, _engine.Events, _provisionalArmed, _settings, buySide, sellSide);
    }

    private static System.Drawing.Color ToDrawingColor(System.Windows.Media.Color color)
        => System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
```

- [ ] **Step 5: Bauen**

Run: `dotnet build`
Expected: Build erfolgreich.

Schlägt es an `FillPolygon`, `DrawPolygon`, `GetXByBar`, `GetYByPrice`, `FirstVisibleBarNumber` oder `RenderPen.DashStyle` fehl: die Notizen aus Task 1 heranziehen und die Aufrufe anpassen. Fehlt eine Polygon-Methode ganz, den Marker aus drei `DrawLine`-Aufrufen zusammensetzen.

- [ ] **Step 6: Tests laufen lassen**

Run: `dotnet test`
Expected: PASS, unverändert — Rendering ist nicht unit-getestet, die Abnahme erfolgt visuell in Task 16.

- [ ] **Step 7: Commit**

```bash
git add -A
git commit -m "Add pool line and sweep rendering

Renderers receive coordinate conversion as delegates rather than ATAS chart
objects, which keeps the drawing code short and independent of how the platform
maps bars and prices onto pixels.

Consumed pools stay on the chart dashed and faded instead of disappearing, so it
stays visible that liquidity was harvested at that level. Armed markers are hollow
because that penetration may still turn out to be a genuine breakout."
```

---

### Task 16: Deploy und Abnahme im Chart

Die Aufgaben davor beweisen, dass die Logik stimmt. Diese beweist, dass sie im echten Chart auch sichtbar wird — das kann kein Unit-Test.

**Files:**
- Modify: `CLAUDE.md` (Status, Bekanntes)
- Create: `docs/verification-notes.md`

**Interfaces:**
- Consumes: alles
- Produces: ein in ATAS laufender Indikator und ein Abnahmeprotokoll.

- [ ] **Step 1: Release bauen und deployen**

ATAS schließen, dann:

```powershell
./deploy.ps1
```

Expected: `deployed StopHunt.dll` und `deployed StopHunt.Core.dll`.

- [ ] **Step 2: Auf einem NQ-Chart laden**

ATAS starten, NQ-Chart öffnen (M5, mindestens zwei Handelstage Historie), Indikator „Stop Hunt" hinzufügen.

Expected: Der Indikator lädt ohne Fehler, im Log unter `%APPDATA%\ATAS\Logs` steht keine Exception.

- [ ] **Step 3: Pool-Linien prüfen**

Sichtprüfung gegen den Chart:

- Liegen Linien auf sichtbaren Doppel-Hochs und Doppel-Tiefs?
- Ist die Overnight-Range korrekt abgegrenzt? **Das ist der schärfste Test der Zeitzonen-Logik.** Liegen ONH/ONL um Stunden verschoben, stimmt die UTC-Annahme aus Task 14 nicht — dann `ToUtc` korrigieren, nicht die `SessionClock`.
- Sind starke Pools sichtbar kräftiger gezeichnet als schwache?
- Bleiben verbrauchte Pools gestrichelt stehen?

- [ ] **Step 4: Einen Sweep manuell gegenprüfen**

Einen markierten Hunt heraussuchen und im Chart nachvollziehen:

- Ist der Preis tatsächlich durch das Level gehandelt?
- Ist er innerhalb des eingestellten Fensters zurückgekommen?
- Deckt die Sweep-Zone den Docht ab?
- Wirkt der Score plausibel gegenüber dem, was der Footprint zeigt?

- [ ] **Step 5: Settings-Änderung ohne Neuladen prüfen**

`Return Window (seconds)` von 300 auf 60 stellen und den Dialog bestätigen.

Expected: Der Chart aktualisiert sich sofort, ohne dass der Indikator neu hinzugefügt werden muss, und es verschwinden Events. Zurück auf 300 bringt sie wieder.

**Passiert nichts, ist die Kernanforderung aus der Spec verletzt** — dann prüfen, ob `RecalculateValues()` in den Settern wirklich greift.

- [ ] **Step 6: `MinScore` als reinen Anzeigefilter prüfen**

`Min Score to Display` auf 8 stellen, dann zurück auf 0.

Expected: Marker verschwinden und kommen vollständig zurück, ohne dass der Chart neu berechnet wird.

- [ ] **Step 7: Verhalten auf einem Tick-Chart prüfen**

Denselben Indikator auf einen NQ-Tick- oder Volumen-Chart legen.

Expected: Sweeps werden weiterhin erkannt. Das Rückkehrfenster misst in Sekunden, muss hier also unverändert funktionieren — der Grund, warum es nicht in Bars gemessen wird.

- [ ] **Step 8: Abnahmeprotokoll schreiben**

`docs/verification-notes.md` anlegen mit dem Ergebnis jedes Schritts, den tatsächlich beobachteten Werten und allem, was nachjustiert werden sollte. Das ist die Grundlage für die Kalibrierung an echten Charts.

- [ ] **Step 9: `CLAUDE.md` aktualisieren**

Den Status von „Spec geschrieben, noch kein Code" auf den tatsächlichen Stand ändern, den SDK-Blocker entfernen, sofern erledigt, und die in Task 1 verifizierten API-Erkenntnisse eintragen.

- [ ] **Step 10: Commit**

```bash
git add -A
git commit -m "Verify the indicator on live NQ charts

Records what was checked in the platform: pool placement against visible equal
highs and lows, overnight range boundaries as the sharpest test of the timezone
handling, settings taking effect without a chart reload, and MinScore behaving as
a pure display filter.

Also confirms the seconds-based return window works unchanged on tick charts,
which is the reason it is not measured in bars."
```

---

## Selbstprüfung des Plans

**Spec-Abdeckung.** Jeder Abschnitt der Spec hat eine Aufgabe: Domänenmodell → 2, Settings → 3 und 13, Pool-Stärke → 4, die drei Detektoren → 5, 8, 9, Registry → 6, Zeitzonen → 7, Zustandsautomat → 10, Metriken und Score → 11, Datenfluss → 12, Adapter → 14, Darstellung → 15, Abnahme → 16.

**Zwei bewusste Abweichungen von der Spec**, beide in der jeweiligen Aufgabe begründet:

1. **Zwei Projekte statt einem** (Task 1). Der Compiler erzwingt damit die Regel „keine ATAS-Typen in Core", statt sie der Disziplin zu überlassen. Preis: zwei DLLs im Deploy. Task 1 prüft als Allererstes, ob ATAS das lädt — schlägt das fehl, fällt die Architektur auf ein Projekt zurück, bevor irgendetwas darauf aufbaut.
2. **`VolumeRatio` misst pro Bar statt in Summe** (Task 11). Die Spec-Formel verglich eine Mehr-Bar-Summe mit einem Ein-Bar-Durchschnitt, wodurch ein länger dauernder Sweep allein durch seine Dauer wie ein Volumen-Spike ausgesehen hätte. Task 11 enthält die Spec-Korrektur als ersten Schritt.

**Eine bewusste Einschränkung gegenüber der Vereinbarung** (Task 14): Bestätigung erfolgt beim Bar-Schluss, nicht intrabar. Der `Armed`-Zustand bleibt echtzeitfähig über eine zustandsfreie Vorschau. Volle Intrabar-Bestätigung hätte Snapshot und Rollback des Engine-Zustands je Tick erfordert.

**Typ-Konsistenz.** `Bar`, `PriceLevel`, `LiquidityPool`, `SweepGeometry`, `SweepTrackerResult`, `OrderflowMetrics`, `SweepEvent` und `StopHuntSettings` werden je genau einmal definiert und danach unverändert verwendet. `TicksToPrice` und `PriceToTicks` sind die einzigen Umrechnungen zwischen Ticks und Preis.
