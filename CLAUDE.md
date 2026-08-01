# atas-stop-hunt

ATAS-Indikator zur Erkennung von Stop-Hunts / Liquidity Sweeps. Ziel-Artefakt ist eine
.NET-DLL, die in ATAS als Indikator geladen wird.

## Stand (Stand: 2026-08-01)

**Die Fachlogik ist weitgehend gebaut und geprüft.** Branch: `feature/stop-hunt-indicator`.
Testlage: **113 Tests grün**, Build warnungsfrei.

| Aufgabe | Stand |
|---|---|
| 1 Werkzeugkette + ATAS-API-Sondierung | ✅ |
| 2 Kern-Datentypen + BarBuilder | ✅ |
| 3 `StopHuntSettings` | ✅ |
| 4 Pool-Stärke | ✅ |
| 5 `SwingPoolDetector` | ✅ |
| 6 `PoolRegistry` | ✅ |
| 7 `SessionClock` | ✅ |
| 8 `SessionPoolDetector` | ✅ |
| 9 `ReferenceLevelDetector` | ✅ |
| 10 `SweepTracker` | ✅ |
| 11 `OrderflowScorer` | in Nachkontrolle |
| 12 `StopHuntEngine` (Verdrahtung) | offen — **hier weitermachen** |
| 13 ATAS-Settings-Properties | ✅ |
| 14 `OnCalculate`-Adapter | offen |
| 15 Rendering | offen |
| 16 Abnahme im Chart | offen, **braucht den Nutzer** |

**Arbeitsweise:** Ausführung nach [`docs/superpowers/plans/2026-08-01-stop-hunt-indicator.md`](docs/superpowers/plans/2026-08-01-stop-hunt-indicator.md),
ein Subagent je Aufgabe plus getrennte Prüfung. Vollständiges Protokoll aller Prüfbefunde:
[`docs/handover/2026-08-01-progress-log.md`](docs/handover/2026-08-01-progress-log.md).

---

## ⚠️ Beim Wiedereinstieg zuerst lesen

### 1. Offener kritischer Defekt — Pools altern nach der falschen Uhr

**Symptom, wenn ungefixt:** Overnight-Hoch/Tief, Vortages- und Vorwochen-Level erscheinen im Chart
**gar nicht**. Nur Swing-Level funktionieren. Zwei der drei Detektoren fallen lautlos aus.

**Ursache:** `LiquidityPool.CreatedBarIndex` ist die Bar, die das Extrem *gebildet* hat. Session- und
Referenz-Detektoren veröffentlichen den Pool aber erst beim Session-/Tages-/Wochenwechsel — auf M1
rund 930 (Overnight) bis 1380 (Handelstag) Bars später. `PoolRegistry.RemoveStalePools` altert gegen
`MaxPoolAgeBars` (500) und wirft den Pool deshalb in derselben Bar wieder weg, in der er entsteht.

**Warum kein Test das findet:** Alle 150 Testszenarien umfassen 11–20 Bars innerhalb einer Session.
Der Defekt braucht mehrere hundert Bars Abstand.

**Korrektur ist geschrieben** — Commit `52c6cd9` auf `wt/task-12`, 151 Tests grün, Build sauber.
**Aber sie ist noch nicht geprüft und nicht gemerged.** Nächster Schritt ist genau das: Review des
Bereichs `6274d41..52c6cd9`, dann mergen. Inhalt der Korrektur:

- `LiquidityPool` bekommt zusätzlich `PublishedBarIndex`.
- `PoolRegistry.Add` nimmt einen Bar-Index entgegen und setzt ihn; die drei Aufrufstellen im Engine
  ziehen nach.
- `RemoveStalePools` altert gegen `PublishedBarIndex` statt `CreatedBarIndex`.
- `PoolStrengthCalculator` bleibt unverändert — für die *Stärke* ist „seit Entstehung" richtig.
- Test ergänzen: ein Pool, dessen Entstehungs-Bar weiter zurückliegt als `MaxPoolAgeBars`, muss seine
  Veröffentlichungs-Bar überleben.

### 2. Zweig- und Arbeitskopien-Zustand

- Arbeitszweig: **`feature/stop-hunt-indicator`**, zuletzt `cc0b1bd`, **135 Tests grün**.
- **`wt/task-12` ist NICHT gemerged.** Enthält zwei Commits: `6274d41` (Engine-Verdrahtung, bereits
  geprüft und freigegeben) und `52c6cd9` (die Korrektur aus Punkt 1, **noch ungeprüft**), zusammen
  151 Tests grün. Arbeitskopie: `../atas-sh-wt/task-12`.
- Alle anderen `wt/*`-Zweige sind gemerged und können samt Arbeitskopien unter
  `../atas-sh-wt/` entfernt werden (`git worktree remove`, dann `git branch -d`).

### 3. Nächster Schritt

Aufgabe 12 abschließen (Punkt 1 verifizieren, mergen), dann Aufgabe 14 → 15 → 16 nach Plan.
Die Aufgaben-Briefings liegen fertig unter `.superpowers/sdd/2026-08-01-stop-hunt-indicator/`.

### 4. Offene Punkte für die Abnahme (Aufgabe 16)

- Prüfen, ob `RedrawChart(new RedrawArg(Rectangle.Empty){ForceRedraw=true})` den Chart wirklich neu
  zeichnet. Falls ja, können `MinScore` und die Sichtbarkeits-Schalter von `RecalculateValues()` auf
  den billigeren Redraw-Pfad wechseln.
- Zurückgestellte Kleinbefunde stehen im Protokoll unter „minor (deferred)".

> **Maßgebliches Dokument ist die Spec:**
> [`docs/superpowers/specs/2026-08-01-stop-hunt-indicator-design.md`](docs/superpowers/specs/2026-08-01-stop-hunt-indicator-design.md)
> Sie enthält alle konkreten Formeln, Defaults und Grenzfälle. Diese Datei hier ist die Kurzfassung —
> bei Widersprüchen gilt die Spec.

## Erklärungsniveau

Dieses Projekt ist fachlich vom Handel her getrieben, nicht von der Softwareseite. Erklärungen
richten sich danach aus:

- **Fachliches darf fachlich sein.** Sweep, Reclaim, Absorption, ONH/ONL, Delta-Divergenz sind
  gesetzte Begriffe — hier nicht vereinfachen.
- **Technisches muss einfach sein.** SDK, Assembly, Compiler, Repository, Unit-Test, Reflection:
  solche Begriffe beim ersten Auftauchen in einem Satz erklären, mit einem Bild statt einer
  Definition. Bewährtes Beispiel: „Runtime = der Motor, der fertige Programme ausführt.
  SDK = der Werkzeugkasten, der Programme baut."
- **Keine Codeschnipsel als Antwort auf eine Verständnisfrage.** Erst in Worten erklären, was
  passiert und warum es für die Arbeit am Indikator zählt.
- **Klar trennen, was von Hand zu tun ist und was von allein läuft.** Nie raten lassen, wer am
  Zug ist.
- **Bei Zahlen aus den Settings immer die Einheit mitliefern**, die im Chart sichtbar ist: Ticks
  *und* NQ-Punkte (1 Tick = 0,25 Punkte).

## Sprache

Konversation mit dem Nutzer: **Deutsch**. Code, Bezeichner, Commit-Messages und
Code-Kommentare: **Englisch**. Auch die **Beschriftungen im ATAS-Einstellungsdialog sind englisch**
(ATAS' eigene Oberfläche ist englisch, Fachbegriffe wie Sweep/Reclaim/Absorption haben keine guten
deutschen Entsprechungen).

---

## Zielumgebung

| Was | Wert |
|---|---|
| ATAS-Version | 8.0.14.396 |
| Installationspfad | `C:\Program Files (x86)\ATAS Platform` |
| **Target Framework** | **`net10.0-windows`** — ATAS 8.0.14 ist selbst auf .NET 10 gebaut (per Reflection verifiziert) |
| Referenz-Assemblies | `ATAS.Indicators.dll`, `ATAS.Indicators.Technical.dll`, `ATAS.DataFeedsCore.dll`, `ATAS.Types.dll`, `OFT.Rendering.dll`, `OFT.Attributes.dll`, `Utils.Common.dll` |
| Deploy-Ziel | `%APPDATA%\ATAS\Indicators\StopHunt.dll` |
| Zielinstrument | **NQ** (E-mini NASDAQ-100, CME), Tick 0,25 — alle Tick-Defaults sind darauf kalibriert |
| Chart-Typen | Zeit-Charts (M1–M15) **und** Tick-/Volumen-Charts |

### Build — offener Blocker

Auf dieser Maschine ist **kein .NET SDK installiert**, nur die Runtimes 7.0.0 / 8.0.3 / 10.0.3.
Vor dem ersten Build nötig:

```
winget install Microsoft.DotNet.SDK.10
```

Weitere Build-Hinweise:

- ATAS-Referenzen mit `<Private>false</Private>`.
- ATAS sperrt geladene Indikator-DLLs. **Vor jedem Deploy ATAS schließen** — und prüfen, ob der
  Prozess `OFT.Platform` wirklich beendet ist. Er hängt nach dem Schließen des Fensters öfter noch
  minutenlang nach und sperrt weiter.
- Deploy umfasst **zwei** DLLs: `StopHunt.dll` **und** `StopHunt.Core.dll`. Dass ATAS beide lädt,
  ist am 2026-08-01 im Chart verifiziert worden.

### Verifizierte API-Fallen

Maßgeblich ist [`docs/atas-api-notes.md`](docs/atas-api-notes.md) — dort stehen die per Reflection
gespiegelten Signaturen. Was der Plan falsch geraten hatte und was es wirklich ist:

| Thema | Realität |
|---|---|
| **Preis → Bildschirmhöhe** | `ChartInfo.GetYByPrice` **existiert nicht**. Für Preis-Chart-Overlays: `ChartInfo.PriceChartContainer.GetYByPrice(price, false)`. **Nicht** `Container.GetYByValue` — das rechnet in der eigenen Panel-Skala des Indikators, die ohne Datenreihe leer ist, und zeichnet alles an den oberen Chartrand. Im Chart nachgemessen. |
| **Bar → Bildschirmbreite** | `ChartInfo.PriceChartContainer.GetXByBarNumber(barIndex)` |
| **Zeitzone** | `TimeZoneInfo.FindSystemTimeZoneById("America/Chicago")` wirft auf dieser Maschine. Nur die Windows-Kennung `"Central Standard Time"` funktioniert. Der Fallback ist tragend, keine Absicherung. |
| **`DisplayNameAttribute`** | Das BCL-Attribut aus `System.ComponentModel`, kein OFT-Typ. |
| **`RenderPen`** | Kein `IDisposable` — kein `using`. |
| **`Container`** | Nullable, braucht Null-Prüfung in `OnRender`. |
| **`RedrawChart`** | Nicht parameterlos, erwartet ein `RedrawArg`. Ob ein Redraw ohne Neuberechnung damit wirklich greift, ist **noch offen** — bis zur Klärung rufen auch die reinen Anzeige-Setter `RecalculateValues()`. |

---

## Fachliches Modell

### Grundprinzip

Ein Stop-Hunt ist: Preis handelt durch einen Liquiditäts-Pool (löst die dort liegenden Stops aus)
und kehrt innerhalb eines Zeitfensters zurück.

Zwei Festlegungen, die aus der Abstimmung mit dem Nutzer stammen und **nicht wieder aufgeweicht
werden dürfen**:

1. **Die Durchstich-Tiefe ist kein Kriterium.** Der Markt kann 5–10 Ticks über das Level gehen und
   damit die Liquidität vollständig abgreifen. Es gibt **keinen Max-Tiefen-Filter**. Die Tiefe wird
   nur als beschreibende Metrik erfasst. Mindesttiefe ist rein physikalisch: ≥ 1 Tick *durch* das
   Level, sonst wurde kein Stop ausgelöst.
2. **Das Rückkehr-Zeitfenster ist die einzige Abgrenzung zum echten Ausbruch.** Reclaim im Fenster
   = Hunt. Kein Reclaim = Breakout.

Daraus folgt: *Jeder* Durchstich verbraucht die Liquidität, egal ob Hunt oder Ausbruch. Der Reclaim
entscheidet nur über das **Label**, nicht darüber, ob die Stops geholt wurden. Ein penetrierter Pool
wird in beiden Fällen auf `Consumed` gesetzt.

### Zeitmessung

Intern wird **in Sekunden** gemessen, nicht in Bars — nur so funktioniert das Rückkehrfenster auf
Tick- und Volumen-Charts, wo Bars nicht zeitgleich lang sind. Ein optionales Bar-Limit gibt es
zusätzlich als Deckel (0 = aus).

### Zustandsautomat (je Pool)

```
Idle ──Preis handelt ≥1 Tick durch das Level──▶ Armed
                                                 │
        Reclaim um Puffer, innerhalb Fenster ────┼──▶ Confirmed   → Event + voller Marker
                                                 │
        Fenster abgelaufen ohne Reclaim ─────────┴──▶ Expired     → echter Ausbruch, Marker weg
```

- `Armed` zeichnet einen gedimmten Marker als Frühwarnung. Dieser Marker **verschwindet bei
  `Expired` wieder** — bewusster, gekennzeichneter Repaint. Das ist gewollt, kein Bug.
- Reclaim gilt erst als vollzogen, wenn der Preis das Level um einen konfigurierbaren **Puffer**
  (Default 2–3 Ticks) wieder in die Gegenrichtung durchhandelt. Filtert Gesäge direkt am Level.
- **Der Score ist kein Gate.** Die Geometrie entscheidet, *ob* ein Event entsteht; der Score
  bestimmt nur Farbe und Intensität des Markers. Ein optionaler `MinScore`-Filter blendet schwache
  Events aus (Default 0 = alles zeigen).

### Liquiditäts-Pools

Drei Detektoren, jeweils einzeln abschaltbar:

| Detektor | Inhalt |
|---|---|
| **Swing / Equal H-L** | Fraktale (Default 2 Bars links/rechts). Swing-Extrema innerhalb der Toleranz (Default 2 Ticks) werden zu **einem** Equal-High/Low-Pool verschmolzen, mit Stärke-Bonus je Mitglied. Hauptlieferant. |
| **Session + IB** | **Overnight High/Low (ONH/ONL)** als wichtigster Typ — für Index-Futures das meistbeachtete Session-Level. Dazu Initial Balance (erste 60 Min RTH) und RTH-Range. Ein laufendes Session-Extrem ist beweglich und **noch kein Pool** — es friert erst mit Session-Ende ein. Zeiten in Börsenzeit (CT) konfiguriert. |
| **Referenz-Level** | PDH / PDL / PDC, PWH / PWL. Bei Index-Futures zwei Varianten: RTH-only (Default) oder inkl. Globex. |

**Bewusst weggelassen:** Volume-Profile-Kanten (VAH/VAL/POC), DOM-/Iceberg-/Spoofing-Modul,
Trade-Size-Fingerprint. Das DOM-Modul flog raus, weil ATAS kein historisches Level 2 speichert —
es wäre live-only und nicht backtestbar.

### Pool-Stärke — Skala 0–10

Multiplikativ aus vier Faktoren:

| Faktor | Begründung |
|---|---|
| Typ-Basisgewicht | Equal Highs > Session-Extrem > PDH/PDL > einzelner Swing. Je sichtbarer für alle, desto mehr Stops. |
| Berührungszahl | Jede abgewiesene Berührung hinterlässt neue Stops und zieht Breakout-Orders an. Stärkster dynamischer Faktor. |
| Prominenz | Wie weit sich der Preis nach Bildung vom Level entfernt hat. Herausstechende Levels sind sichtbarere Referenzen. |
| Alter | Wächst bis zu einer Obergrenze, dann Plateau. Ab `MaxPoolAge` fliegt der Pool raus. |

Pools innerhalb der Merge-Toleranz werden zusammengefasst (verhindert Linien-Bündel).

### Event-Metriken

**Geometrie:** Pool-Typ + Stärke (0–10) · Penetration in Ticks · Dauer jenseits des Levels in
Sekunden · Reclaim-Geschwindigkeit in Ticks/s

**Orderflow** (alle aus Footprint-Daten — historisch reproduzierbar, überleben Chart-Reload):

| Metrik | Aussage |
|---|---|
| **Trapped Volume** | Kontrakte, die jenseits des Levels gehandelt wurden = Zahl der jetzt falsch positionierten Trader. Anschaulichste Kennzahl. |
| **Delta-Divergenz** | Aggressiv ins Hoch gekauft, Preis fällt trotzdem zurück → die Käufer *waren* die Stops. Kernsignal. |
| **Absorption-Ratio** | Volumen in der Extrem-Preiszelle gegenüber Nachbarzellen bei ausbleibendem Preisfortschritt. Fingerabdruck des passiv nachfüllenden Liquiditäts-Bots. |
| **Volumen-Spike** | Volumen jenseits des Levels gegen gleitenden Durchschnitt. |
| **Versagte Imbalances** | Gestapelte Imbalances im Docht, die anschließend nicht trugen. |

### Score — Skala 0–10

Startgewichte, alle in den Settings änderbar:

| Komponente | Gewicht |
|---|---|
| Delta-Divergenz | 35 % |
| Absorption | 25 % |
| Volumen-Spike | 20 % |
| Versagte Imbalances | 10 % |
| Reclaim-Geschwindigkeit | 10 % |

Diese Gewichte sind eine **begründete Vermutung, keine Wahrheit**. Der Nutzer will sie an echten
Charts nachjustieren — deshalb müssen alle Tuning-Parameter in den Settings offen liegen, damit
Nachjustieren kein Rekompilieren erfordert.

### Darstellung

Bewusst schlank. **Keine Alerts, keine HUD-Textbox, kein Score-Sub-Panel** — vom Nutzer abgewählt.

- **Pool-Linien** — horizontal ab Entstehungs-Bar. Farbe nach Seite: *Buy-Side* (über Hochs) /
  *Sell-Side* (unter Tiefs). Deckkraft und Dicke skalieren mit der Stärke 0–10. Verbrauchte Pools
  werden gestrichelt/ausgegraut noch N Bars weitergezeichnet, statt zu verschwinden.
- **Sweep-Zone** — Rechteck vom Pool-Level bis zum Durchstich-Extrem, über die Bars von `Armed`
  bis `Confirmed`. Die Ernte-Zone.
- **Marker** — Dreieck am Bestätigungs-Bar, Farbintensität nach Score. `Armed` als hohle, gedimmte
  Variante. Score-Zahl als kleines Label, abschaltbar.

Jedes Element einzeln in den Settings abschaltbar.

---

## Architektur

Ein Projekt, eine DLL. Fachlogik in `Core/` mit reinen POCO-Ein-/Ausgaben, **ohne ATAS-Typen** —
dadurch mit synthetischen Bars unit-testbar, ohne ATAS zu starten. Nur `StopHuntIndicator.cs`
spricht mit ATAS.

```
src/StopHunt/
  Core/
    LiquidityPool.cs          Preis, Typ, Seite, Alter, Berührungen, Stärke, Zustand
    PoolRegistry.cs           aktive Pools, Merging innerhalb Toleranz, Ausaltern
    Detectors/
      SwingPoolDetector.cs        Fraktale + Equal-High/Low-Clustering
      SessionPoolDetector.cs      Overnight-Range (ONH/ONL), Initial Balance, RTH-Range
      ReferenceLevelDetector.cs   PDH/PDL/PDC, PWH/PWL
    SweepTracker.cs           Zustandsautomat je Pool
    OrderflowScorer.cs        Delta-Divergenz, Volumen-Spike, Absorption, Imbalances
    SweepEvent.cs             Ergebnis-Record mit allen Metriken
  Rendering/
    PoolLineRenderer.cs
    SweepRenderer.cs
  StopHuntIndicator.cs        ATAS-Einstiegspunkt: Settings, OnCalculate, OnRender
tests/StopHunt.Tests/         xUnit gegen Core/, synthetische Bars
```

**Datenfluss pro Bar:** Detektoren melden Pools an die Registry → SweepTracker prüft jeden aktiven
Pool gegen High/Low und den laufenden Zustand → bei `Confirmed` berechnet der OrderflowScorer aus
den Footprint-Daten den Score → fertiges `SweepEvent` in die Event-Liste → Renderer zeichnen daraus.

Abhängigkeiten laufen strikt in eine Richtung: Detektoren kennen die Registry nicht, die Registry
kennt den Tracker nicht, die Renderer kennen nur fertige Events.

### Settings

Gruppen: `Modules` · `Pools` · `Sessions` · `Sweep` · `Score` · `Display`

**Harte Regel:** Jeder Parameter aus der Spec muss im ATAS-Dialog änderbar sein. Keine festverdrahtete
Zahl in der Logik — ein Wert, der nur im Quelltext steht, ist ein Fehler. Setter rufen
`RecalculateValues()`, damit Änderungen ohne Chart-Neuladen greifen.

### Konventionen

- Indikator-Klasse erbt von `ATAS.Indicators.Indicator`, Rendering über
  `OnRender(RenderContext, DrawingLayouts)`.
- Berechnung bar-basiert (`OnCalculate(int bar, decimal value)`).
- **Kein `static` State** — ATAS instanziiert Indikatoren pro Chart mehrfach.

### Tests

xUnit gegen `Core/`, mit einem Bar-Builder für synthetische Candles inklusive Footprint-Daten.
Abgedeckt: Equal-High-Erkennung, Pool-Merging, die drei Automaten-Übergänge, Fenster- und
Puffer-Grenzfälle, Score-Berechnung. Läuft ohne ATAS und ohne Chart.
