# atas-stop-hunt

ATAS-Indikator zur Erkennung von Stop-Hunts / Liquidity Sweeps. Ziel-Artefakt ist eine
.NET-DLL, die in ATAS als Indikator geladen wird.

Status: Design-Phase. Noch kein Code. Spec entsteht unter `docs/superpowers/specs/`.

## Sprache

Konversation mit dem Nutzer: **Deutsch**. Code, Bezeichner, Commit-Messages und
Code-Kommentare: **Englisch**.

## Zielumgebung

| Was | Wert |
|---|---|
| ATAS-Version | 8.0.14.396 |
| Installationspfad | `C:\Program Files (x86)\ATAS Platform` |
| Referenz-Assemblies | `ATAS.Indicators.dll`, `ATAS.Indicators.Technical.dll`, `ATAS.DataFeedsCore.dll`, `ATAS.Types.dll`, `OFT.Rendering.dll`, `OFT.Attributes.dll`, `Utils.Common.dll` |
| Deploy-Ziel | `%APPDATA%\ATAS\Indicators\<name>.dll` |
| Assembly-Architektur | MSIL (ATAS-Prozess ist x86-Build-Verzeichnis, Assemblies sind AnyCPU) |

## Build

- **Noch offen:** Auf dieser Maschine ist **kein .NET SDK installiert** — nur die Runtimes
  7.0.0 / 8.0.3 / 10.0.3. Für `dotnet build` muss das .NET 8 SDK nachinstalliert werden.
- Referenzen auf die ATAS-DLLs per `<Reference>` mit `<Private>false</Private>`, damit beim
  Deploy nur die eigene DLL kopiert wird.
- ATAS lädt Indikator-DLLs beim Start. Eine geladene DLL ist gesperrt: vor dem Rebuild ATAS
  schließen, sonst schlägt das Kopieren fehl.

## Konventionen

- Indikator-Klassen erben von `ATAS.Indicators.Indicator`, Rendering über
  `OnRender(RenderContext, DrawingLayouts)`.
- Berechnung ist bar-basiert (`OnCalculate(int bar, decimal value)`); Tick-/Trade-Daten über
  `OnNewTrade` bzw. `MarketDepth`-Callbacks, sofern aktiviert.
- Kein State über `static` — ATAS instanziiert Indikatoren pro Chart mehrfach.
