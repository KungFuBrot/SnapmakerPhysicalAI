# SnapmakerPhysicalAI

**Physical AI am eigenen Schreibtisch:** Ein KI-Agent sieht über eine Kamera, was auf der Arbeitsfläche eines
Snapmaker 2.0 A350T liegt, plant daraus einen Job (lasern, fräsen, drucken) und führt ihn aus.
Dabei sitzt immer eine deterministische Sicherheitsschicht zwischen dem Agenten und der Maschine.

> Status: **Phase 1 in Arbeit.** Die Steuer-App läuft in der Emulation; die WLAN-Verbindung zum echten Gerät
> ist geschrieben und getestet, aber noch nicht an der Maschine erprobt. Erstes Ziel ist ein Mal-Bot
> (Stift statt Laser), Kamera und KI folgen in späteren Phasen. Plan: [docs/roadmap.md](docs/roadmap.md).
> Referenzprojekt, entwickelt in C# / .NET 10.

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

## Sicherheit

Laser und Fräse können Menschen verletzen und Brände auslösen. Dieses Projekt ersetzt keine Aufsicht: Echte Jobs nur mit Schutzbrille,
geschlossenem Gehäuse und in Reichweite des Not-Aus.
