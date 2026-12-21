# SnapmakerPhysicalAI

**Physical AI am eigenen Schreibtisch:** Ein KI-Agent sieht über eine Kamera, was auf der Arbeitsfläche eines
Snapmaker 2.0 A350T liegt, plant daraus einen Job (lasern, fräsen, drucken) und führt ihn aus.
Dabei sitzt immer eine deterministische Sicherheitsschicht zwischen dem Agenten und der Maschine.

> Status: **Phase 1 in Arbeit.** Die Steuer-App läuft in der Emulation; die WLAN-Verbindung zum echten Gerät
> ist geschrieben und getestet, aber noch nicht an der Maschine erprobt. Erstes Ziel ist ein Mal-Bot
> (Stift statt Laser), Kamera und KI folgen in späteren Phasen. Plan: [docs/roadmap.md](docs/roadmap.md).
> Referenzprojekt, entwickelt in C# / .NET 10.

## Stand

| Bereich | Stand |
|---|---|
| Fertig | Phase 0 (Befehle, `SafetyGuard`, Simulator) und in Phase 1 Steuer-App, Emulation und 3D-Ansicht |
| Geschrieben, am Gerät ungeprüft | WLAN-Verbindung und Gerätesuche, getestet gegen eine nachgebaute Gegenstelle |
| Umfang | rund 2.600 Zeilen Code und Tests (C#, Razor, JavaScript, CSS) |
| Tests | 40 von 40 grün in GitHub Actions (29 xUnit-Testmethoden, davon 5 mit mehreren Fällen) |
| Als Nächstes | Erstinbetriebnahme am echten A350T, Arbeitsraum nachmessen, PIN-Schutz |

```mermaid
flowchart LR
    subgraph harness["LlmHarness"]
        loop["AgentLoop"]
    end
    cam["Kamera<br/>Phase 4"] --> agent["KI-Agent<br/>Phase 5"]
    loop -.->|"Phase 5"| agent
    agent -->|"nur typisierte Befehle"| guard
    browser(["Browser<br/>PC oder Handy"]) -->|"SignalR"| app["Steuer-App<br/>Blazor + 3D-Ansicht"]
    app --> session["MachineSession<br/>Freigabe, Soll/Ist"]
    session --> guard["SafeMachine + SafetyGuard<br/>prüft jeden Befehl"]
    guard --> emu["EmulatedMachine<br/>Echtzeit, 3D"]
    guard --> http["SnapmakerHttpConnection<br/>WLAN, Port 8080, Token"]
    disc["SnapmakerDiscovery<br/>UDP-Broadcast"] --> http
    http --> device["Snapmaker 2.0 A350T<br/>noch nie verbunden"]
    pen["Stifthalter<br/>Phase 2–3"] -.-> device
    class app,session,guard,emu,loop fertig
    class http,disc,device ungeprueft
    class cam,agent,pen geplant
    classDef fertig fill:#00a86b,stroke:#000,color:#000
    classDef ungeprueft fill:#fff,stroke:#000,stroke-width:2px,color:#000
    classDef geplant fill:#fff,stroke:#666,stroke-dasharray:5 4,color:#333
```

Grün: fertig und getestet. Weiß mit Rahmen: geschrieben, am echten Gerät ungeprüft. Gestrichelt: geplant.
Jeder Befehl an die Maschine läuft durch den `SafetyGuard`, egal ob er aus der App oder später vom KI-Agenten kommt.

### Phasen

| Phase | Ergebnis | Status |
|---|---|---|
| 0 | Grundgerüst: typisierte Befehle, `SafetyGuard`, Simulator, Tests | fertig (10.11.2026) |
| 1 | Steuer-App: Achsen und Bett bewegen, am echten Gerät und in einer visuellen Emulation | in Arbeit |
| 2 | Mal-Bot: Stifthalter, Bild in Bahnen umwandeln, fester Ablauf | geplant |
| 3 | Stiftwechsel über Achsbewegungen (sofern machbar) | geplant |
| 4 | Kamera zur Auswertung und Überwachung, Kalibrierung mit ArUco-Markern | geplant |
| 5 | Malen mit KI und Kamera, Agent auf Basis von LlmHarness | geplant |

### Arbeitspakete in Phase 1

| Nr. | Paket | Status |
|---|---|---|
| 1.1 | Befehl `Jog` (relativer Schritt), Regeln für Schrittweite, Z-Untergrenze, Leerlauf | fertig, Tests grün |
| 1.2 | `EmulatedMachine`: Bewegung in Echtzeit mit Vorschub, Referenzfahrt | fertig, Tests grün |
| 1.3 | `SnapmakerHttpConnection` und Gerätesuche | Tests grün, am Gerät ungeprüft |
| 1.4 | App: Verbinden, Freigabe, Referenzfahrt, Schritte, Fahrt auf Koordinaten, Stopp, Protokoll | fertig, in der Emulation im Browser geprüft |
| 1.5 | 3D-Ansicht der Maschine (three.js) | fertig, im Browser geprüft (PC- und Handybreite) |
| 1.6 | Erstinbetriebnahme am echten Gerät | offen |
| 1.7 | Arbeitsraum und Referenzposition nachmessen und ins Profil eintragen | offen |
| 1.8 | PIN-Schutz, bevor die App im WLAN freigegeben wird | offen |

Details, WLAN-Schnittstelle und offene Fragen: [docs/phase-1.md](docs/phase-1.md).

## Idee

Sprachmodelle können planen, aber sie dürfen keinen Laser direkt ansteuern. Das Projekt trennt deshalb strikt:

```
Kamera ──► Wahrnehmung ──► Agent (LLM) ──► MachineCommand ──► SafetyGuard ──► Maschine
             (Vision)       plant mit          (kleiner,         (Regeln,        (WLAN / USB /
                            Werkzeugen         geschlossener     kein Ermessen)   Simulator)
                                               Befehlssatz)
```

- **Geschlossener Befehlssatz:** Der Agent erzeugt keinen freien G-Code, sondern typisierte Befehle (`Home`, `MoveTo`, `LaserOn`, …). Nur was modelliert ist, lässt sich prüfen.
- **SafetyGuard:** Arbeitsraum je Werkzeugkopf, Vorschubgrenzen, Laser nur mit Laserkopf, bei geschlossenem Gehäuse und unter einer Leistungsgrenze. Abgelehnte Befehle erreichen die Maschine nie.
- **Simulator zuerst:** Jeder Agentenlauf geht erst gegen `SimulatedMachine`, das G-Code und Zustand protokolliert.

## Projektstruktur

| Pfad | Inhalt |
|---|---|
| `src/Snapmaker.Core` | Geometrie, Maschinenprofil, Befehle, `SafetyGuard`, `SafeMachine`, Emulation, WLAN-Verbindung, Gerätesuche |
| `src/Snapmaker.App` | Steuer-App (Blazor) für PC und Smartphone-Browser: Achsen verfahren, 3D-Ansicht, Freigabe und Stopp |
| `src/Snapmaker.Cli` | Demo: Quadrat lasern im Simulator, unzulässiger Befehl wird gestoppt |
| `tests/Snapmaker.Tests` | xUnit-Tests der Sicherheitsregeln, der Emulation und der Verbindung (gegen eine nachgebaute Gegenstelle) |
| `docs/roadmap.md` | Phasen 1 bis 5 und Ideensammlung |
| `docs/phase-1.md` | Plan, Schutzregeln, WLAN-Schnittstelle und Erstinbetriebnahme für Phase 1 |

## Starten

```bash
dotnet test
```

```bash
dotnet run --project src/Snapmaker.App
```

Danach `http://localhost:5350` öffnen und "Emulation" wählen. Vor dem ersten Verbinden mit dem echten Gerät
die Liste "Erstinbetriebnahme" in [docs/phase-1.md](docs/phase-1.md) durchgehen.

Hinweis für Windows: Ist "Smart App Control" eingeschaltet, blockiert Windows selbst gebaute .NET-Programme
("An Application Control policy has blocked this file"). Dann lassen sich App und Tests auf diesem Rechner nicht starten.

## Zusammenspiel mit LlmHarness

Der Agent wird nicht mit einem fertigen Framework gebaut, sondern mit der eigenen Harness aus
[LlmHarness](https://github.com/KungFuBrot/LlmHarness). Die Maschinenbefehle werden dort als Werkzeuge registriert.
Freigaben durch den Menschen laufen über die Permission-Hooks der Harness.

## Verlauf

| Datum | Commit | Inhalt |
|---|---|---|
| 10.11.2026 | M0: Grundgerüst mit Sicherheitsschicht, Simulator, Tests und Roadmap | Typisierte Befehle (`Home`, `MoveTo`, `LaserOn`, `LaserOff`), `SafetyGuard` mit Arbeitsraum- und Laserregeln, Simulator, CLI-Demo, Tests, CI (16 Dateien, +1.007 Zeilen) |
| 16.11.2026 | Phase 1: Steuer-App (Blazor) mit Emulation und WLAN-Verbindung | `Jog` und neue Regeln, `EmulatedMachine`, WLAN-Verbindung nach dem Vorbild von Luban, Gerätesuche, `MachineSession`, Blazor-Seite mit 3D-Ansicht, nachgebaute Gegenstelle, Phase-1-Plan (24 Dateien, +2.535 / −40 Zeilen) |
| 16.11.2026 | Token speichern, bevor die Verbindung als bestätigt gilt | Reihenfolge in `MachineSession` korrigiert |
| 16.11.2026 | Phase-1-Plan: Teststand aus GitHub Actions eingetragen | 40 von 40 Tests grün; lokal blockierte Smart App Control noch jeden Start |
| 16.11.2026 | Steuer-App startbar machen: Router und Framework-Skripte | `Routes.razor` und `UseStaticWebAssets`; danach in der Emulation im Browser geprüft |

## Als Nächstes

- Erstinbetriebnahme am echten A350T nach der Acht-Schritte-Liste in [docs/phase-1.md](docs/phase-1.md), Hand am Netzschalter (1.6).
- Referenzposition nach der Referenzfahrt notieren und Arbeitsraum nachmessen (1.7).
- PIN-Schutz, bevor das Smartphone die App im WLAN nutzt (1.8).
- Am Gerät klären: Meldet `/status` Arbeits- oder Maschinenkoordinaten? Blockiert `/execute_code`, bis die Bewegung fertig ist?
  Gibt es über WLAN einen sauberen Abbruch einer laufenden Bewegung?
- Danach Phase 2: Stifthalter konstruieren, Werkzeugtyp `Pen` mit `PenUp` / `PenDown`, SVG in Bahnen umwandeln.

## Sicherheit

Laser und Fräse können Menschen verletzen und Brände auslösen. Dieses Projekt ersetzt keine Aufsicht: Echte Jobs nur mit Schutzbrille,
geschlossenem Gehäuse und in Reichweite des Not-Aus.

Jede Bewegung passiert diese Regeln, in der Emulation wie am Gerät. Was abgelehnt wird, wird nie gesendet.

| Regel | Bedeutung |
|---|---|
| Erst ansehen, dann bewegen | Nach dem Verbinden mit dem echten Gerät ist die Bewegung gesperrt, bis sie in der App freigegeben wird |
| Nur referenziert | Ohne Referenzfahrt keine Bewegung |
| Nur im Leerlauf | Meldet die Maschine nicht `IDLE`, geht nichts raus |
| Arbeitsraum | X 0–320 mm, Y 0–350 mm, Z 0–330 mm |
| Z-Untergrenze | Einstellbar, am echten Gerät standardmäßig 20 mm |
| Kleine Schritte | Höchstens 50 mm je Schritt und 3000 mm/min |
| Einer nach dem anderen | Der nächste Befehl geht erst raus, wenn die Maschine die Zielposition meldet |
| Soll/Ist-Kontrolle | Weicht die gemeldete Position vom Ziel ab, sperrt die App die Bewegung wieder |
| Stopp | Sperrt sofort und verwirft alles Wartende; der echte Not-Aus ist der Schalter am Gerät |
| Firmware als zweite Linie | Die Endlagen der Firmware bleiben aktiv, die App schaltet sie nie ab |
| Laser | Nur mit Laserkopf, bei geschlossenem Gehäuse und unter einer Leistungsgrenze |
