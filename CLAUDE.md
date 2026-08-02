# atas-stop-hunt

ATAS-Indikator zur Erkennung von Stop-Hunts / Liquidity Sweeps. Ziel-Artefakt ist eine
.NET-DLL, die in ATAS als Indikator geladen wird.

## Stand (Stand: 2026-08-02, Abend)

**Die Fachlogik ist fertig. Das Rendering wird gerade grundlegend umgebaut,** weil sich in der
Chart-Abnahme (Aufgabe 16) ein tiefliegender Fehler zeigte, der weit über eine Kleinigkeit
hinausging. Branch: `feature/stop-hunt-indicator`. Testlage: **157 Tests grün**, Build warnungsfrei
(beide DLLs) — die Tests sind von diesem Fehler nicht betroffen, weil Rendering nicht unit-getestet
wird (das war schon immer so vorgesehen, siehe „Tests" weiter unten in dieser Datei).

| Aufgabe | Stand |
|---|---|
| 1–14 | ✅ (unverändert, siehe vorherige Einträge) |
| 15 Rendering | ✅ fachlich, aber **wird gerade umgebaut** (siehe Punkt 1 unten) |
| 16 Abnahme im Chart | **läuft, hat den Umbau ausgelöst — hier weitermachen** |

**Arbeitsweise:** Ausführung nach [`docs/superpowers/plans/2026-08-01-stop-hunt-indicator.md`](docs/superpowers/plans/2026-08-01-stop-hunt-indicator.md),
ein Subagent je Aufgabe plus getrennte Prüfung. Vollständiges Protokoll aller Prüfbefunde:
[`docs/handover/2026-08-01-progress-log.md`](docs/handover/2026-08-01-progress-log.md).

---

## ⚠️ Beim Wiedereinstieg zuerst lesen

### 1. Der eigentliche Grund für den Umbau: Pool-Linien und Marker zogen nicht mit dem Chart mit

Bei der Chart-Abnahme (Aufgabe 16) hat der Nutzer über viele Runden hinweg live in ATAS getestet
und geschraubt. Befund: Pool-Linien und Marker blieben beim Verschieben/Zoomen des Charts an ihrer
alten Bildschirmposition „eingefroren", während die Kerzen normal weiterzogen — teilweise
verschwanden sie beim Reinzoomen sogar ganz. Das war kein kleiner Darstellungsfehler, sondern
betraf die Kernfunktion: ohne korrekt mitziehende Marker ist der Indikator beim Traden unbrauchbar.

**Mehrstündige Fehlersuche direkt am Chart, alles dokumentiert in
[`docs/atas-api-notes.md`](docs/atas-api-notes.md)** (Abschnitt „RenderContext-based drawing does
not reliably track pan/zoom"). Ausprobiert und wieder verworfen: `DrawingLayouts`-Anmeldung
erweitert, Sichtbereichs-Werte von `priceContainer` statt vom Indikator selbst gelesen, eine
Clip-Region-Theorie (widerlegt), ein fehlender `context.Clear()`-Aufruf (**aktiv schädlich** — das
löscht die *komplette* Chart-Fläche inklusive der Kerzen selbst, nicht nur unsere eigene Zeichnung;
nicht wieder einbauen).

**Tatsächliche Ursache:** Rohes Pixel-Zeichnen über `RenderContext` in `OnRender` ist grundsätzlich
der falsche Weg für Dinge, die dauerhaft an einer Kerze/einem Preis kleben sollen — ATAS' eigene
Kerzen und von Hand gezeichnete Linien funktionieren nur deshalb tadellos, weil sie *nicht* so
gezeichnet werden. Es gibt eine zweite, komplett getrennte native Zeichenobjekt-API (`TrendLines`
für Linien, `AddText` für Text/Marker), bei der man ATAS nur Bar-Nummer und Preis übergibt und die
Plattform sich selbst um Position, Pan und Zoom kümmert — derselbe Mechanismus wie bei von Hand
gezeichneten Linien.

### 2. Umbau ist implementiert, aber noch NICHT gemerged und noch NICHT live getestet

- Arbeitszweig: **`wt/rendering-rework`**, Commit **`f15c38a`**, Arbeitskopie
  `../atas-sh-wt/rendering-rework`. Abgezweigt von `feature/stop-hunt-indicator` @ `57ae811`.
- Build sauber, 157/157 Tests grün (unverändert — dieser Umbau betrifft nur `src/StopHunt/`, nicht
  `StopHunt.Core`, deshalb keine Testauswirkung).
- Was geändert wurde: `PoolLineRenderer.cs` komplett entfernt, Pool-Linien laufen jetzt über
  `ExtendedIndicator.TrendLines` (mit `IsRay=true` bei aktiven Pools — die Linie zieht sich damit
  von selbst bis zum aktuellen rechten Rand, ganz ohne dass der Code "die aktuelle Bar" kennen
  muss). Marker/Score-Label laufen über `AddText`/`DrawingText`-Objekte (Dreieck-Unicode-Zeichen
  ▲/▼/△/▽ statt gezeichnetem Polygon). Synchronisiert wird beim tatsächlichen Bar-Abschluss in
  `OnCalculate`, nicht mehr bei jedem `OnRender`-Aufruf (der viel häufiger feuert, als sich die
  Fachdaten ändern).
- **Bewusst unverändert gelassen:** Die Sweep-Zonen (halbtransparente Rechtecke) haben keine native
  Entsprechung gefunden — die laufen weiter über den alten, fehleranfälligen `RenderContext`-Weg.
  Bekanntes, akzeptiertes Risiko für diesen Umbau, nicht mehr.
- **Eigenständiger Fund unterwegs:** Für `AddText`-Objekte gibt es keine entdeckte Lösch-Methode und
  keine einsehbare Liste (anders als bei `TrendLines`). Marker werden deshalb nicht wirklich entfernt,
  sondern „blank" geschaltet (leerer Text, durchsichtige Farben) und wiederverwendet — siehe
  Code-Kommentare in `StopHuntIndicator.cs` (`HideMarker`, `_armedMarkerObjects`).

### 3. Nächster Schritt — Live-Test mit dem Nutzer, DANACH Review, DANACH Merge

Noch nichts davon ist am echten Chart bestätigt. Offene Punkte, die nur ein echter Chart klären
kann (siehe auch Code-Kommentare und `docs/atas-api-notes.md`):

1. Zieht eine `IsRay=true`-Linie beim Pan/Zoom tatsächlich sauber bis zum aktuellen Rand mit? Das
   ist der ganze Sinn des Umbaus.
2. Wird ein „blank" geschalteter (leerer Text, durchsichtige Farbe) `DrawingText` wirklich
   unsichtbar, oder bleibt ein Rest-Artefakt (leerer Rahmen/Kasten) sichtbar?
3. Landet die geratene 13-Parameter-`AddText`-Überladung wirklich an der richtigen Bar/Preis-Position
   (der Code setzt `Bar`/`TextPrice`/`Text`/`Textcolor` sicherheitshalber nochmal explizit über die
   echten Property-Setter — das ist ein Sicherheitsnetz, kein Beweis).
4. `isAbovePrice` wurde geraten (rein optisch, falls falsch).

**Ablauf beim nächsten Mal:** Deploy erfordert `ATAS schließen` **oder** nur den Indikator vom
Chart entfernen (reicht auch, ATAS muss nicht komplett zu — neu entdeckt in dieser Sitzung, spart
Zeit). Dann `wt/rendering-rework` deployen (Build+Kopieren, wie gehabt, ggf. `deploy.ps1`
anpassen oder manuell wie in dieser Sitzung), Indikator neu hinzufügen, Pan/Zoom/Reinzoomen testen.
Erst wenn das am echten Chart überzeugt: eine unabhängige Code-Prüfung (wie bei den anderen
Aufgaben), dann Merge nach `feature/stop-hunt-indicator`, dann erst zurück zum normalen
Task-16-Ablaufprotokoll unten.

### 4. Der ursprüngliche Aufgabe-16-Ablaufplan (danach wieder relevant)

Volles Protokoll (Schritt für Schritt) steht in
`.superpowers/sdd/2026-08-01-stop-hunt-indicator/task-16-brief.md`. Zwei Prüfpunkte daraus bleiben
wichtig, sobald das Rendering steht:

- **Overnight-Range (ONH/ONL):** Sitzt sie zur richtigen Uhrzeit? Schärfster Test dafür, ob ATAS'
  Zeitstempel wirklich UTC sind, wie der Code bislang annimmt — ist sie um Stunden verschoben, muss
  `ToUtc` in `StopHuntIndicator.cs` korrigiert werden, nicht die Session-Logik.
- **Settings ohne Neuladen:** `Return Window (seconds)` im Dialog ändern und bestätigen — der Chart
  muss sich sofort aktualisieren, ohne den Indikator neu hinzuzufügen.

### 5. Weitere offene Punkte für die Abnahme

- Prüfen, ob `RedrawChart(new RedrawArg(Rectangle.Empty){ForceRedraw=true})` den Chart wirklich neu
  zeichnet. Falls ja, können `MinScore` und die Sichtbarkeits-Schalter von `RecalculateValues()` auf
  den billigeren Redraw-Pfad wechseln.
- Prüfen, ob `IndicatorCandle.Time`/`LastTime` wirklich UTC liefern (bislang nur per Reflection als
  `DateTime` verifiziert, nicht die Zeitzonen-Semantik). Falls nicht, muss `ToUtc` in
  `StopHuntIndicator.cs` angepasst werden — nicht `SessionClock`.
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

### Build

.NET 10 SDK ist installiert (`dotnet --list-sdks` zeigt `10.0.302`), Build und Tests laufen auf
dieser Maschine ohne weitere Einrichtung.

Build-Hinweise:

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
