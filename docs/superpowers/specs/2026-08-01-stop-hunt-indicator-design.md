# Spec — ATAS Stop-Hunt-Indikator

**Datum:** 2026-08-01
**Status:** abgestimmt, bereit für Implementierungsplan
**Zielinstrument:** NQ (E-mini NASDAQ-100, CME)

---

## 1. Ziel

Ein ATAS-Indikator, der Stop-Hunts (Liquidity Sweeps) erkennt: Der Preis handelt durch einen
Liquiditäts-Pool, löst die dort liegenden Stops aus und kehrt innerhalb eines Zeitfensters zurück.

Der Indikator beantwortet drei Fragen visuell:

1. **Wo liegen Stops?** — Liquiditäts-Pools mit Stärke 0–10.
2. **Wurden sie geholt?** — Sweep-Erkennung mit Zustandsautomat.
3. **War es ein Hunt oder ein echter Ausbruch?** — Rückkehr-Zeitfenster plus Orderflow-Score 0–10.

### Nicht im Umfang

Bewusst weggelassen, jeweils mit Begründung:

| Weggelassen | Grund |
|---|---|
| Volume-Profile-Kanten (VAH/VAL/POC) | Reaktions-, keine Stop-Zonen. Spart erhebliche Komplexität. |
| DOM-/Iceberg-/Spoofing-Modul | ATAS speichert kein historisches Level 2 → live-only, überlebt keinen Chart-Reload, nicht backtestbar. |
| Trade-Size-Fingerprint | Nutzen unklar gegenüber dem Aufwand; Absorption deckt die Bot-Erkennung bereits ab. |
| Alerts, HUD-Textbox, Score-Sub-Panel | Vom Nutzer abgewählt. |
| Runde Zahlen als Pool-Typ | Nicht angefordert. |
| Cross-Instrument-Bestätigung (ES/NQ) | ATAS-Indikatoren sind chart-lokal; instrumentübergreifende Daten wären ein eigenes Projekt. |

---

## 2. Zielumgebung

| Was | Wert |
|---|---|
| ATAS-Version | 8.0.14.396, `C:\Program Files (x86)\ATAS Platform` |
| Target Framework | `net10.0-windows` (ATAS 8.0.14 ist selbst auf .NET 10 gebaut) |
| Deploy-Ziel | `%APPDATA%\ATAS\Indicators\StopHunt.dll` |
| Instrument | **NQ**, Tick-Größe 0,25 Punkte |
| Chart-Typen | Zeit-Charts (M1–M15) **und** Tick-/Volumen-Charts |

**Build-Blocker:** Kein .NET SDK installiert (nur Runtimes 7.0.0 / 8.0.3 / 10.0.3). Vor dem ersten
Build: `winget install Microsoft.DotNet.SDK.10`.

**API-Stand:** Ein Metadaten-Scan der installierten DLLs hat die Existenz von `IndicatorCandle`,
`PriceVolumeInfo`, `GetAllPriceLevels`, `RenderContext`, `DrawingLayouts`, `OnCalculate`,
`OnRender`, `InstrumentInfo` und `TickSize` bestätigt. Das ist ein **Namens-Nachweis, keine
Signatur-Prüfung** — die exakten Signaturen sind erst nach SDK-Installation verifizierbar. Erster
Schritt der Implementierung ist deshalb ein API-Probe-Build.

---

## 3. Domänenmodell

### 3.1 Zwei unverhandelbare Festlegungen

Beide stammen direkt vom Nutzer und dürfen nicht wieder aufgeweicht werden:

**(A) Die Durchstich-Tiefe ist kein Kriterium.** Der Markt kann 5–10 Ticks über ein Level laufen und
damit die Liquidität vollständig abgreifen. Es gibt **keinen Max-Tiefen-Filter**. Die Tiefe wird nur
als beschreibende Metrik erfasst. Die Mindesttiefe ist rein physikalisch begründet: mindestens
`MinPenetrationTicks` *durch* das Level, sonst wurde kein Stop ausgelöst.

**(B) Das Rückkehr-Zeitfenster ist die einzige Abgrenzung zum echten Ausbruch.** Reclaim innerhalb
des Fensters = Hunt. Kein Reclaim = Breakout.

**Folgerung:** *Jeder* Durchstich verbraucht die Liquidität — Hunt wie Ausbruch. Der Reclaim
entscheidet nur über das **Label**, nicht darüber, ob die Stops geholt wurden. Ein penetrierter Pool
geht in beiden Fällen auf `Consumed`.

### 3.2 Zeitmessung

Intern wird **in Sekunden** gemessen, nicht in Bars. Nur so funktioniert das Rückkehrfenster auch
auf Tick- und Volumen-Charts, wo Bars nicht zeitgleich lang sind. `MaxReturnBars` existiert
zusätzlich als optionaler Deckel (0 = aus).

### 3.3 Begriffe

| Begriff | Bedeutung |
|---|---|
| **Buy-Side-Liquidität** | Über Hochs. Dort liegen Kauf-Stops (Stops von Shorts) und Breakout-Kauforders. |
| **Sell-Side-Liquidität** | Unter Tiefs. Dort liegen Verkaufs-Stops (Stops von Longs). |
| **Pool** | Ein Preisniveau mit vermuteter Stop-Konzentration, mit Stärke 0–10. |
| **Penetration** | Preis handelt ≥ `MinPenetrationTicks` durch das Pool-Level. |
| **Reclaim** | Preis handelt ≥ `ReclaimBufferTicks` wieder in die Gegenrichtung durch das Level zurück. |

---

## 4. Komponenten

Ein Projekt, eine DLL. Die Fachlogik liegt in `Core/` und arbeitet ausschließlich mit eigenen
POCOs — **keine ATAS-Typen**. Dadurch ist die gesamte Erkennungslogik mit synthetischen Bars
unit-testbar, ohne ATAS zu starten.

```
src/StopHunt/
  Core/
    Bar.cs                      POCO-Bar inkl. Footprint (Adapter-Grenze zu ATAS)
    LiquidityPool.cs            Datenmodell + Zustand
    PoolRegistry.cs             aktive Pools, Merging, Ausaltern
    Detectors/
      SwingPoolDetector.cs      Fraktale + Equal-High/Low-Clustering
      SessionPoolDetector.cs    Overnight-Range, Initial Balance, RTH-Range
      ReferenceLevelDetector.cs PDH/PDL/PDC, PWH/PWL
    SweepTracker.cs             Zustandsautomat je Pool
    OrderflowScorer.cs          Delta-Divergenz, Volumen-Spike, Absorption, Imbalances
    SweepEvent.cs               Ergebnis-Record
    StopHuntSettings.cs         reiner Parameter-Container
  Rendering/
    PoolLineRenderer.cs
    SweepRenderer.cs
  StopHuntIndicator.cs          ATAS-Einstiegspunkt: Settings, OnCalculate, OnRender
tests/StopHunt.Tests/
```

### 4.1 Abhängigkeitsrichtung

Strikt einseitig:

```
Detectors ──▶ PoolRegistry ──▶ SweepTracker ──▶ OrderflowScorer ──▶ SweepEvent ──▶ Renderer
```

Detektoren kennen die Registry nicht (sie geben Pools zurück, die der Indikator einspeist). Die
Registry kennt den Tracker nicht. Die Renderer kennen nur fertige Events und Pools. Kein `static`
State — ATAS instanziiert Indikatoren pro Chart mehrfach.

### 4.2 Die Adapter-Grenze: `Bar`

`Core.Bar` ist das einzige Eingabeformat der Fachlogik:

```csharp
public sealed record Bar(
    int      Index,
    DateTime OpenTimeUtc,
    DateTime CloseTimeUtc,
    decimal  Open, High, Low, Close,
    decimal  Volume,
    IReadOnlyList<PriceLevel> Levels);   // Footprint, aufsteigend nach Preis

public sealed record PriceLevel(decimal Price, decimal BidVolume, decimal AskVolume)
{
    public decimal Volume => BidVolume + AskVolume;
    public decimal Delta  => AskVolume - BidVolume;
}
```

`StopHuntIndicator` baut diese Records aus `IndicatorCandle` / `GetAllPriceLevels()`. Das ist die
**einzige** Stelle im Projekt, an der ATAS-Typen und eigene Typen aufeinandertreffen.

### 4.3 Datenfluss pro Bar

1. Detektoren melden neue oder aktualisierte Pools.
2. `PoolRegistry` nimmt sie auf, merged Pools innerhalb `MergeToleranceTicks`, altert aus.
3. `SweepTracker` prüft jeden aktiven Pool gegen High/Low der Bar und den laufenden Zustand.
4. Bei `Confirmed` berechnet `OrderflowScorer` aus den Footprint-Daten des Sweep-Fensters den Score.
5. Das fertige `SweepEvent` geht in die Event-Liste.
6. Die Renderer zeichnen aus Pools und Events.

---

## 5. Pool-Erkennung

### 5.1 SwingPoolDetector

**Fraktale:** Bar `i` ist ein Swing-High, wenn `High[i]` strikt größer ist als die Highs der
`SwingStrength` Bars links **und** rechts. Ein Swing ist damit erst `SwingStrength` Bars später
bestätigt — das ist inhärent und kein Repaint-Problem, weil er dann endgültig fix ist. Analog für
Swing-Lows.

**Equal-High/Low-Clustering:** Swing-Extrema derselben Seite, deren Preise innerhalb
`EqualLevelToleranceTicks` liegen, werden zu **einem** Pool verschmolzen. Der Pool-Preis ist das
äußerste Extrem des Clusters (höchstes High bei Buy-Side, tiefstes Low bei Sell-Side) — dort liegen
die Stops, nicht am Mittelwert. Ein Cluster mit ≥ 2 Mitgliedern wird zum Typ `EqualHighLow`, ein
einzelner Swing bleibt `SingleSwing`.

**Berührungszählung:** Nähert sich der Preis einem bestehenden Pool bis auf
`EqualLevelToleranceTicks`, ohne ihn zu penetrieren, und entfernt sich anschließend wieder um
mindestens `EqualLevelToleranceTicks * 2`, zählt das als Berührung. Diese Hysterese verhindert, dass
Gesäge am Level die Berührungszahl aufbläht.

### 5.2 SessionPoolDetector

Auf NQ zugeschnitten. Session-Zeiten werden in **Börsenzeit (CT, America/Chicago)** konfiguriert.

| Pool | Fenster (CT) | Fenster (CET, Winter) |
|---|---|---|
| **Overnight High/Low (ONH/ONL)** | 17:00 Vortag – 08:30 | 00:00 – 15:30 |
| **Initial Balance (IBH/IBL)** | 08:30 – 09:30 | 15:30 – 16:30 |
| **RTH High/Low** | 08:30 – 15:00 | 15:30 – 22:00 |

ONH/ONL sind für Index-Futures die meistbeachteten Session-Level — die Stops dort holt typischerweise
der Cash-Open ab. Sie sind der wichtigste Beitrag dieses Detektors.

**Regel für laufende Sessions:** Solange eine Session läuft, ist ihr Extrem beweglich und damit
**noch kein Pool**. Es friert erst mit Session-Ende ein und wird dann handelbares Ziel. Analog friert
die IB nach 60 Minuten ein. Ohne diese Regel würde der Tracker gegen ein wanderndes Level arbeiten.

> **Bekannte Falle — Sommerzeit.** US- und EU-Zeitumstellung fallen auf verschiedene Termine
> (jeweils ein ca. dreiwöchiges Fenster im März und Oktober/November). In diesen Fenstern verschiebt
> sich RTH aus deutscher Sicht um eine Stunde. Deshalb wird in Börsenzeit konfiguriert und die
> Umrechnung an einer einzigen Stelle vorgenommen, mit `SessionTimeZoneOffsetMinutes` als
> Notausgang, falls die Zeitstempel des Feeds anders liegen als erwartet.

### 5.3 ReferenceLevelDetector

PDH / PDL / PDC sowie PWH / PWL. Bei Index-Futures ist „Vortageshoch" mehrdeutig, deshalb zwei
Varianten:

- **RTH-only** (Default) — Extrema der RTH-Session.
- **Full-Session** (`UseFullSessionReferenceLevels`) — inklusive Globex.

Beide sind gültige Pools, aber unterschiedliche Preise. Bei aktivierten beiden entstehen zwei Pools,
die das normale Merging bei Bedarf zusammenfasst.

### 5.4 Pool-Stärke (0–10)

```
strength = clamp(round(typeWeight × touchFactor × prominenceFactor × ageFactor), 0, 10)
```

**Typ-Basisgewicht** — je sichtbarer ein Level für alle Marktteilnehmer, desto mehr Stops:

| Typ | Gewicht |
|---|---|
| `EqualHighLow` | 7,0 |
| `PrevWeekHighLow` | 6,0 |
| `OvernightHighLow` | 5,5 |
| `PrevDayHighLow` | 5,0 |
| `RthHighLow` | 5,0 |
| `InitialBalance` | 4,5 |
| `PrevDayClose` | 3,5 |
| `SingleSwing` | 3,0 |

**Modifikatoren:**

| Faktor | Formel | Bereich |
|---|---|---|
| `touchFactor` | `1 + TouchBonus × (touches − 1)` | 1,0 – 1,6 (gedeckelt) |
| `prominenceFactor` | `0,85 + 0,30 × min(prominenceTicks / ProminenceRefTicks, 1)` | 0,85 – 1,15 |
| `ageFactor` | `0,90 + 0,10 × min(ageBars / AgeRefBars, 1)` | 0,90 – 1,00 |

`prominenceTicks` ist der maximale Abstand, den der Preis nach Bildung des Pools von ihm erreicht
hat. Ein Hoch, von dem sich der Markt weit entfernt hat, ist eine sichtbarere Referenz als eines
mitten im Gedränge.

Das Deckeln bei 10 ist beabsichtigt: ein fünffach berührtes, prominentes Equal High **soll** die
Höchstwertung bekommen.

### 5.5 PoolRegistry

**Merging:** Zwei Pools derselben Seite innerhalb `MergeToleranceTicks` werden zu einem
zusammengefasst. Der überlebende Pool bekommt den äußeren Preis, den höheren Typ-Rang, die Summe der
Berührungen und das ältere Entstehungsdatum. Verhindert Linien-Bündel im Chart.

**Ausaltern:** Ein Pool wird entfernt, wenn
(a) er `Consumed` ist und seit dem Verbrauch mehr als `ConsumedPoolVisibleBars` vergangen sind, oder
(b) sein Alter `MaxPoolAgeBars` überschreitet.

**Re-Aktivierung:** Ein `Consumed`-Pool wird nicht wiederbelebt. Bildet sich am selben Preis später
ein neuer Swing, entsteht regulär ein neuer Pool — mit eigener, bei 1 startender Berührungszahl.

---

## 6. Sweep-Erkennung

### 6.1 Zustandsautomat, je Pool

```
Idle ──Penetration ≥ MinPenetrationTicks──▶ Armed  (Pool → Consumed)
                                              │
      Reclaim ≥ ReclaimBufferTicks im Fenster ┼──▶ Confirmed  → SweepEvent, voller Marker
                                              │
      Fenster abgelaufen ohne Reclaim ────────┴──▶ Expired    → echter Ausbruch, Marker entfernt
```

Für einen Buy-Side-Pool (`poolPrice` = Hoch), je Preis-Update:

| Zustand | Bedingung | Übergang |
|---|---|---|
| `Idle` | `high ≥ poolPrice + MinPenetrationTicks × tick` | → `Armed`; `armTimeUtc`, `armBarIndex`, `extreme = high` festhalten; Pool auf `Consumed` |
| `Armed` | — | `extreme = max(extreme, high)` fortschreiben |
| `Armed` | `low ≤ poolPrice − ReclaimBufferTicks × tick` | → `Confirmed` |
| `Armed` | `elapsedSeconds > ReturnWindowSeconds` | → `Expired` |
| `Armed` | `MaxReturnBars > 0 && barsSinceArm > MaxReturnBars` | → `Expired` |

Sell-Side spiegelbildlich. Reihenfolge der Prüfungen: **Reclaim vor Ablauf** — erfolgen beide in
derselben Bar, gilt der Hunt.

### 6.2 Repaint — bewusst und benannt

`Armed` zeichnet einen gedimmten Marker als Frühwarnung. Bei `Expired` **verschwindet dieser Marker
wieder**. Das ist ein bewusster, dokumentierter Repaint und der vom Nutzer gewählte Preis für ein
echtzeitfähiges Signal. `Confirmed`-Marker sind endgültig und werden nie zurückgenommen.

### 6.3 Der Score ist kein Gate

Die Geometrie entscheidet, *ob* ein Event entsteht. Der Score bestimmt nur Farbe und Intensität des
Markers.

`MinScore` ist ein reiner **Anzeigefilter**: Das `SweepEvent` wird immer erzeugt und in die
Event-Liste aufgenommen, nur die Renderer überspringen Events unterhalb der Schwelle. Damit ändert
ein Dreh am Filter nie die erkannten Events, sondern nur die Sicht darauf — und Zurückdrehen bringt
sie ohne Neuberechnung zurück. Default 0 = alles zeigen. Erst beobachten, dann filtern.

---

## 7. Metriken und Score

### 7.1 Das Sweep-Fenster

Alle Orderflow-Metriken werden über die Bars von `armBarIndex` bis `confirmBarIndex` berechnet, und
darin **nur über die Preis-Level jenseits des Pool-Levels** (bei Buy-Side: `price > poolPrice`).

### 7.2 Geometrie-Metriken (beschreibend)

| Metrik | Berechnung |
|---|---|
| `PenetrationTicks` | `(extreme − poolPrice) / tick` |
| `SecondsBeyond` | Sekunden zwischen Penetration und Reclaim |
| `ReclaimSpeedTicksPerSec` | `PenetrationTicks / SecondsBeyond` |
| `PoolType`, `PoolStrength` | vom Pool übernommen |

### 7.3 Orderflow-Metriken

| Metrik | Berechnung | Aussage |
|---|---|---|
| `TrappedVolume` | Summe `Volume` aller Level jenseits des Pool-Levels im Fenster | Kontrakte, die jetzt falsch positioniert sind. Die anschaulichste Kennzahl. |
| `SweepDelta` | Summe `Delta` derselben Level | Aggression jenseits des Levels |
| `AbsorptionRatio` | Volumen der Extrem-Preiszelle ÷ mittleres Volumen der `AbsorptionNeighbourCells` Nachbarzellen **in Richtung Pool-Level** (Buy-Side: darunter, Sell-Side: darüber) | Fingerabdruck des passiv nachfüllenden Liquiditäts-Bots |
| `VolumeRatio` | Durchschnittsvolumen pro Bar im Fenster ÷ SMA(Volumen, `VolumeAvgPeriod`) der Bars vor dem Durchstich | Volumen-Spike |
| `FailedImbalanceCount` | Zahl der Level jenseits des Pool-Levels mit diagonaler Imbalance. Buy-Side: `Ask[p] ≥ ImbalanceRatio × Bid[p−1]`. Sell-Side: `Bid[p] ≥ ImbalanceRatio × Ask[p+1]` | gestapelte Imbalances, die anschließend nicht trugen |

Bewusst der Durchschnitt pro Bar, nicht die Summe: sonst würde ein länger dauernder Sweep
allein durch seine Dauer wie ein Volumen-Spike aussehen.

### 7.4 Score-Komponenten (jeweils 0–1)

| Komponente | Formel |
|---|---|
| `deltaDivergence` | `clamp(SweepDelta / (TrappedVolume × DeltaRefRatio), 0, 1)` |
| `absorption` | `clamp((AbsorptionRatio − 1) / (AbsorptionRefRatio − 1), 0, 1)` |
| `volumeSpike` | `clamp((VolumeRatio − 1) / (VolumeSpikeRefRatio − 1), 0, 1)` |
| `failedImbalances` | `clamp(FailedImbalanceCount / FailedImbalanceRef, 0, 1)` |
| `reclaimSpeed` | `clamp(ReclaimSpeedTicksPerSec / ReclaimSpeedRef, 0, 1)` |

**Vorzeichen-Regel für `deltaDivergence`:** Bei einem Buy-Side-Sweep zählt nur **positives**
`SweepDelta` (aggressiv ins Hoch gekauft, Preis fällt trotzdem zurück → die Käufer *waren* die
Stops). Negatives Delta ergibt 0. Sell-Side spiegelbildlich. Das ist das Kernsignal.

```
weighted = 0,35·deltaDivergence + 0,25·absorption + 0,20·volumeSpike
         + 0,10·failedImbalances + 0,10·reclaimSpeed

Score    = 10 × weighted / (Summe aller fünf Gewichte)
```

Die Division durch die Gewichtssumme ist nötig, weil der Nutzer die Gewichte frei ändern kann. Ohne
sie würde die Skala 0–10 verlassen, sobald die Gewichte nicht mehr auf 1,0 summieren. Ist die
Gewichtssumme 0, ist der Score 0.

Alle fünf Gewichte liegen in den Settings offen. Sie sind eine **begründete Vermutung, keine
Wahrheit** — der Nutzer justiert sie an echten Charts nach, und das darf kein Rekompilieren
erfordern.

### 7.4.1 Randfälle

- `TrappedVolume == 0` (kein Footprint verfügbar): alle Orderflow-Komponenten 0, `reclaimSpeed`
  zählt weiter. Score fällt niedrig aus, das Event entsteht trotzdem — die Geometrie stimmt ja.
- `SecondsBeyond == 0` (Penetration und Reclaim im selben Tick): `reclaimSpeed` = 1,0.
- Fehlende Nachbarzellen am Rand: `AbsorptionRatio` = 1,0 (neutral).

---

## 8. Settings

### 8.0 Grundanforderung

**Jeder** in dieser Spec genannte Parameter ist im ATAS-Einstellungsdialog des Indikators sichtbar
und änderbar. Keine der Zahlen — weder Toleranzen noch Zeitfenster, Typ-Gewichte, Score-Gewichte
oder Referenzwerte — darf im Code festverdrahtet sein. Ein Wert, der nur im Quelltext steht, ist ein
Fehler und muss in den Settings nachgezogen werden.

Daraus folgen vier konkrete Implementierungsanforderungen:

1. **Öffentliche Properties mit `[Display]`-Attribut**, mit `GroupName` (die sechs Gruppen unten),
   `Name` und `Order` für eine stabile, lesbare Reihenfolge im Dialog. **Beschriftungen auf
   Englisch** — ATAS' eigene Oberfläche ist englisch, und die Fachbegriffe (Sweep, Reclaim,
   Absorption) haben keine brauchbaren deutschen Entsprechungen. Auch die Gruppennamen sind
   englisch: `Modules`, `Pools`, `Sessions`, `Sweep`, `Score`, `Display`.
2. **Sofortige Wirkung.** Jeder Setter ruft `RecalculateValues()` auf, damit eine Änderung direkt im
   Chart sichtbar wird — ohne Chart-Neuladen und ohne Indikator neu hinzuzufügen. Das ist der
   Unterschied zwischen brauchbarem Kalibrieren und Frust.
3. **Wertebereiche.** Parameter, bei denen unsinnige Eingaben die Logik brechen (Tick-Toleranzen,
   Perioden, Gewichte), bekommen `[Range]`-Grenzen. Gewichte 0–1, Tick-Werte ≥ 0, Perioden ≥ 1.
4. **Persistenz.** Die Werte werden mit dem Chart-Template gespeichert — Standardverhalten von ATAS,
   sofern es echte Properties sind. Eine einmal gefundene Einstellung überlebt damit den Neustart.

### 8.1 Parameter

Gruppen: `Module` · `Pools` · `Sessions` · `Sweep` · `Score` · `Darstellung`

Alle Tick-Defaults sind auf **NQ** kalibriert. Die Werte in der Spalte „Default" sind Startwerte für
die Kalibrierung, keine Festlegungen.

### Module

| Parameter | Default |
|---|---|
| `EnableSwingPools` | true |
| `EnableSessionPools` | true |
| `EnableReferenceLevels` | true |

### Pools

| Parameter | Default | Bedeutung |
|---|---|---|
| `SwingStrength` | 2 | Bars links/rechts für Fraktal-Bestätigung |
| `EqualLevelToleranceTicks` | 8 | 2,00 Punkte — Equal-High-Toleranz und Berührungsradius |
| `MergeToleranceTicks` | 12 | 3,00 Punkte |
| `MaxPoolAgeBars` | 500 | ab hier fliegt der Pool raus |
| `AgeRefBars` | 200 | Plateau des Alters-Faktors |
| `ProminenceRefTicks` | 160 | 40,00 Punkte |
| `TouchBonus` | 0,20 | pro zusätzlicher Berührung, gedeckelt bei 1,6 |
| Typ-Gewichte | s. 5.4 | acht Einzelwerte |

### Sessions

| Parameter | Default |
|---|---|
| `OvernightStart` / `OvernightEnd` (CT) | 17:00 / 08:30 |
| `RthStart` / `RthEnd` (CT) | 08:30 / 15:00 |
| `InitialBalanceMinutes` | 60 |
| `SessionTimeZoneOffsetMinutes` | 0 |
| `UseFullSessionReferenceLevels` | false |

### Sweep

| Parameter | Default |
|---|---|
| `MinPenetrationTicks` | 2 |
| `ReclaimBufferTicks` | 10 (2,50 Punkte) |
| `ReturnWindowSeconds` | 300 |
| `MaxReturnBars` | 0 (aus) |

### Score

| Parameter | Default |
|---|---|
| `WeightDeltaDivergence` | 0,35 |
| `WeightAbsorption` | 0,25 |
| `WeightVolumeSpike` | 0,20 |
| `WeightFailedImbalances` | 0,10 |
| `WeightReclaimSpeed` | 0,10 |
| `DeltaRefRatio` | 0,30 |
| `AbsorptionRefRatio` | 3,0 |
| `AbsorptionNeighbourCells` | 3 |
| `VolumeSpikeRefRatio` | 2,5 |
| `VolumeAvgPeriod` | 20 |
| `ImbalanceRatio` | 3,0 |
| `FailedImbalanceRef` | 3 |
| `ReclaimSpeedRef` | 8,0 Ticks/s |
| `MinScore` | 0 |

### Darstellung

| Parameter | Default |
|---|---|
| `ShowPoolLines` | true |
| `ShowSweepZones` | true |
| `ShowMarkers` | true |
| `ShowArmedMarkers` | true |
| `ShowScoreLabel` | true |
| `ConsumedPoolVisibleBars` | 30 |
| `BuySideColor` / `SellSideColor` | zwei Farben |
| `PoolLineMinWidth` / `PoolLineMaxWidth` | 1 / 3 |

---

## 9. Darstellung

**Pool-Linien** — horizontal ab Entstehungs-Bar bis zum aktuellen Bar. Farbe nach Seite (Buy-Side
über Hochs, Sell-Side unter Tiefs). Deckkraft und Dicke skalieren linear mit der Stärke 0–10
zwischen `PoolLineMinWidth` und `PoolLineMaxWidth`. `Consumed`-Pools werden gestrichelt und
ausgegraut noch `ConsumedPoolVisibleBars` weitergezeichnet, statt zu verschwinden — man soll sehen,
dass dort geerntet wurde.

**Sweep-Zone** — Rechteck vom Pool-Level bis zum Durchstich-Extrem, über die Bars von `armBarIndex`
bis `confirmBarIndex`. Halbtransparent in der Seitenfarbe. Die Ernte-Zone.

**Marker** — Dreieck am Bestätigungs-Bar, Spitze in Reclaim-Richtung. Farbintensität nach Score.
`Armed` als hohle, gedimmte Variante, die bei `Expired` verschwindet. Score-Zahl als kleines Label
daneben.

Jedes Element einzeln abschaltbar. Keine Alerts, keine HUD-Textbox, kein Score-Sub-Panel.

---

## 10. Tests

xUnit gegen `Core/`, ohne ATAS und ohne Chart. Ein `BarBuilder` erzeugt synthetische Bars inklusive
Footprint-Daten mit einer lesbaren Fluent-API.

| Bereich | Fälle |
|---|---|
| **SwingPoolDetector** | Fraktal-Erkennung; kein Swing bei Plateau; Equal-High-Clustering innerhalb/außerhalb Toleranz; Cluster-Preis ist das äußerste Extrem; Berührungszählung mit Hysterese |
| **PoolRegistry** | Merging innerhalb/außerhalb Toleranz; überlebender Pool erbt äußeren Preis, höheren Typ, Summe der Berührungen; Ausaltern nach `MaxPoolAgeBars`; `Consumed` wird nicht wiederbelebt |
| **Stärke** | Typ-Gewichte; `touchFactor`-Deckel; Prominenz- und Alters-Plateau; Clamping bei 10 |
| **SessionPoolDetector** | ONH/ONL friert erst bei Session-Ende ein; laufende Session erzeugt keinen Pool; IB friert nach 60 Min ein; Zeitzonen-Offset |
| **SweepTracker** | alle drei Übergänge; Penetration exakt auf `MinPenetrationTicks` (Grenze inklusiv); Reclaim exakt auf `ReclaimBufferTicks`; Ablauf exakt auf `ReturnWindowSeconds`; Reclaim und Ablauf in derselben Bar → Hunt gewinnt; `MaxReturnBars` als Deckel; Sell-Side spiegelbildlich |
| **OrderflowScorer** | jede Komponente einzeln; Vorzeichen-Regel bei Delta-Divergenz; die drei Randfälle aus 7.4.1; Gesamtscore mit bekannten Gewichten |

Die Automaten-Grenzfälle sind explizit aufgeführt, weil dort die Fehler entstehen: Off-by-one bei
den Schwellen und die Frage, wer gewinnt, wenn Reclaim und Ablauf zusammenfallen.

---

## 11. Risiken

| Risiko | Umgang |
|---|---|
| ATAS-API-Signaturen unverifiziert | Erster Implementierungsschritt ist ein API-Probe-Build gegen die echten DLLs, bevor Fachlogik entsteht. |
| Kein .NET SDK installiert | Blocker vor dem ersten Build; `winget install Microsoft.DotNet.SDK.10`. |
| Footprint-Daten evtl. nicht für alle historischen Bars verfügbar | Score degradiert sauber auf die Geometrie (Randfall in 7.4.1), das Event entsteht trotzdem. |
| Score-Gewichte sind geraten | Alle Parameter in den Settings offen; Kalibrierung an echten NQ-Charts ist eingeplanter Arbeitsschritt, kein Nacharbeiten. |
| Zeitzonen/Sommerzeit | Konfiguration in Börsenzeit, Umrechnung an einer Stelle, `SessionTimeZoneOffsetMinutes` als Notausgang. |
| ATAS sperrt geladene DLLs | Vor jedem Rebuild ATAS schließen. |
| Rendering-Last bei vielen Pools | `MaxPoolAgeBars` und Merging begrenzen die aktive Menge; nur sichtbarer Bar-Bereich wird gezeichnet. |
