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
- **Keine festverdrahteten Zahlen in der Logik.** Jeder Parameter aus der Spec lebt in `StopHuntSettings` und ist im ATAS-Dialog änderbar. Eine Zahl, die nur im Quelltext steht, ist ein Fehler.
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
/// Deleted in Task 12.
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
        // A swing high and a swing low at the same price hold opposite stops.
        var bars = BarBuilder.Create()
            .Bar(10m, 9m).Bar(11m, 10m)
            .Bar(20m, 19m)                 // swing high at 20
            .Bar(11m, 10m).Bar(11m, 10m)
            .Bar(25m, 20m)                 // swing low at 20
            .Bar(26m, 25m).Bar(27m, 26m)
            .Build();

        var (_, pools) = Run(bars);

        Assert.Contains(pools, p => p.Side == PoolSide.BuySide);
        Assert.Contains(pools, p => p.Side == PoolSide.SellSide);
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

**Der Plan wird in Teilen geschrieben.** Tasks 6–16 folgen im nächsten Schritt.
