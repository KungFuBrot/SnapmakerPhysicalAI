# Phase 1 – Steuer-App mit Emulation

Ziel: Eine App, mit der sich die Achsen des Snapmaker 2.0 A350T bewegen lassen. Dieselbe Bedienung steuert
wahlweise das echte Gerät im WLAN oder eine 3D-Emulation. **Das echte Gerät darf dabei nicht beschädigt werden.**

## Aufbau

```
Browser auf PC oder Smartphone (Blazor-Seite, 3D-Ansicht)
        │  SignalR
Snapmaker.App  ── MachineSession ── SafeMachine ── SafetyGuard
                                         │
                      ┌──────────────────┴──────────────────┐
              EmulatedMachine                      SnapmakerHttpConnection
          (bewegt sich in Echtzeit)               (WLAN, Port 8080, wie Luban)
```

- `src/Snapmaker.Core`: Befehle, Regeln, Emulation, WLAN-Verbindung, Gerätesuche. Keine UI.
- `src/Snapmaker.App`: Blazor-App (C#, interaktiv auf dem Server). Die Seite `ControlPage.razor` spricht direkt
  mit `MachineSession`; es gibt keine eigene HTTP-API. Nur die 3D-Ansicht ist JavaScript (`wwwroot/view.js`, three.js).
- Die 3D-Ansicht zeigt immer die Position, die die verbundene Maschine meldet, egal ob Emulation oder echtes Gerät.
- Es gibt genau eine Sitzung: Alle offenen Browser sehen und steuern dieselbe Maschine.

## Smartphone

- **Jetzt:** Die App läuft auf dem PC, das Smartphone öffnet sie im selben WLAN im Browser. Dazu die App mit
  `dotnet run --project src/Snapmaker.App --urls http://0.0.0.0:5350` starten und am Handy `http://<IP des PC>:5350`
  öffnen. Das Layout passt sich schmalen Bildschirmen an. Ohne `--urls` ist die App nur am PC erreichbar.
- **Achtung:** Die App hat keine Anmeldung. Wer im WLAN die Adresse kennt, kann die Maschine bewegen.
  Vor dem Dauerbetrieb im Netz braucht sie eine PIN (offenes Paket 1.8).
- **Später, ohne PC:** Eine reine Browser-App kann den Snapmaker nicht direkt ansprechen (UDP-Suche und
  die HTTP-Schnittstelle der Maschine sind aus dem Browser nicht erreichbar). Der Weg dafür ist eine
  .NET-MAUI-Blazor-Hybrid-App für Android, die dieselbe Razor-Seite und `Snapmaker.Core` wiederverwendet.
  Dafür wandern die Komponenten dann in eine Razor-Klassenbibliothek.

## Achsen des A350T

| Achse | Was sich bewegt | Arbeitsraum |
|---|---|---|
| X | Werkzeugkopf auf dem Querträger, links/rechts | 0 bis 320 mm |
| Y | Das Bett, vor/zurück | 0 bis 350 mm |
| Z | Querträger an den beiden Türmen, hoch/runter | 0 bis 330 mm |

## Schutz des echten Geräts

Die Regeln sind deterministisch und gelten für Emulation und Gerät gleich. Was abgelehnt wird, wird nie gesendet.

1. **Erst ansehen, dann bewegen.** Nach dem Verbinden mit dem echten Gerät ist die Bewegung gesperrt.
   Sie muss in der App ausdrücklich freigegeben werden. Die Emulation ist sofort frei.
2. **Nur referenziert.** Ohne Referenzfahrt keine Bewegung. Der Zustand wird von der Maschine gelesen, nicht angenommen.
3. **Nur im Leerlauf.** Meldet die Maschine etwas anderes als `IDLE` (z. B. laufender Druck), wird nichts gesendet.
4. **Arbeitsraum.** Das Ziel jeder Bewegung muss im Arbeitsraum liegen.
5. **Z-Untergrenze.** Einstellbar; Standard am echten Gerät 20 mm. Schützt Bett und Werkzeug, solange
   die tatsächliche Werkzeuglänge nicht eingemessen ist.
6. **Kleine Schritte, begrenzter Vorschub.** Höchstens 50 mm je Schritt, höchstens 3000 mm/min.
7. **Ein Befehl nach dem anderen.** Der nächste Befehl geht erst raus, wenn die Maschine die Zielposition meldet.
8. **Soll/Ist-Kontrolle.** Weicht die gemeldete Position nach einer Bewegung vom erwarteten Ziel ab,
   sperrt die App die Bewegung wieder. Das fängt falsche Annahmen über das Koordinatensystem ab.
9. **Stopp.** Der Stopp-Knopf sperrt sofort und verwirft alles Wartende. Eine bereits laufende Einzelbewegung
   (höchstens 50 mm) fährt die Firmware zu Ende. **Der echte Not-Aus ist der Schalter am Gerät.**
10. **Firmware als zweite Linie.** Die Endlagen der Firmware bleiben aktiv; die App schaltet sie nie ab.

## WLAN-Schnittstelle des Snapmaker 2.0

Nicht offiziell dokumentiert. Die Angaben stammen aus dem Quelltext von Snapmaker Luban
(`SstpHttpChannel.ts`, `heartBeat.ts`, `BroadcastMachineFinder.ts`) und dem Werkzeug sm2uploader.
Basis: `http://<IP>:8080/api/v1`.

| Zweck | Aufruf | Hinweise |
|---|---|---|
| Suche | UDP-Broadcast `discover` an Port 20054 | Antwort `Name@IP\|model:…\|status:…` |
| Verbinden | `POST /connect`, Formularfeld `token` (leer beim ersten Mal) | Antwort enthält `token`, `series`, `headType` |
| Bestätigung | `GET /status?token=…` wiederholen | `204` = wartet auf "Ja" am Touchscreen, `200` = verbunden |
| Zustand | `GET /status?token=…` alle 2 s | Felder u. a. `status`, `x`, `y`, `z`, `homed`, `offsetX/Y/Z` |
| G-Code | `POST /execute_code`, Felder `token`, `code` | eine Zeile je Aufruf |
| Gehäuse | `GET /enclosure?token=…` | `isReady`, `isDoorEnabled`, `led`, `fan` |
| Trennen | `POST /disconnect`, Feld `token` | |

`headType`: 1 Druckkopf, 2 Fräse, 3 Laser 1,6 W, 4 Laser 10 W, 5 Doppelextruder, 6 Laser 20 W, 7 Laser 40 W, 8 Fräse 200 W, 9 Laser 2 W.

Das Token wird lokal unter `%LOCALAPPDATA%\SnapmakerPhysicalAI` gespeichert, damit die Bestätigung am
Touchscreen nur einmal nötig ist. Es liegt nie im Repository.

## Arbeitspakete

| Nr. | Paket | Status |
|---|---|---|
| 1.1 | Befehl `Jog` (relativer Schritt), Regeln für Schrittweite, Z-Untergrenze, Leerlauf | Tests grün (GitHub Actions) |
| 1.2 | `EmulatedMachine`: Bewegung in Echtzeit mit Vorschub, Referenzfahrt | Tests grün (GitHub Actions) |
| 1.3 | `SnapmakerHttpConnection` und Gerätesuche | Tests grün (GitHub Actions), am Gerät ungeprüft |
| 1.4 | App: Verbinden, Freigabe, Referenzfahrt, Schritte, Fahrt auf Koordinaten, Stopp, Protokoll (Blazor) | Sitzungslogik getestet (GitHub Actions); Blazor-Seite baut, noch nie gestartet |
| 1.5 | 3D-Ansicht der Maschine | im Browser geprüft (gegen Ersatz-API, vor der Umstellung auf Blazor) |
| 1.0 | Entscheidung: .NET-Programme auf dem Entwicklungsrechner ausführbar machen (siehe unten) | offen |
| 1.6 | Erstinbetriebnahme am echten Gerät (Liste unten) | offen |
| 1.7 | Arbeitsraum und Referenzposition nachmessen und ins Profil eintragen | offen |
| 1.8 | PIN-Schutz, bevor die App im WLAN freigegeben wird (Smartphone) | offen |

## Blocker: Smart App Control

Auf dem Entwicklungsrechner ist Windows "Smart App Control" eingeschaltet. Es blockiert jedes selbst gebaute
.NET-Programm, auch `dotnet test` und die ältere CLI-Demo. Stand 16.11.2026: Die Lösung baut ohne Fehler,
lokal läuft deshalb nichts. Die Tests laufen in GitHub Actions (40 von 40 grün auf dem Branch
`phase-1-steuer-app`). `Snapmaker.App` selbst ist noch nie gestartet worden; nur die 3D-Ansicht wurde im Browser geprüft.
Entschieden am 16.11.2026: Das Projekt bleibt bei C# mit Blazor. Wege, es zu starten: Smart App Control
abschalten (lässt sich nur durch Neuinstallation von Windows wieder einschalten), in WSL oder auf einem
anderen Rechner ausführen, oder vorerst nur die Tests über GitHub Actions laufen lassen.

## Erstinbetriebnahme am echten Gerät

Der Code für das echte Gerät hat Tests gegen eine nachgebaute Gegenstelle, aber keinen Lauf an der Maschine.
Deshalb in dieser Reihenfolge vorgehen, Hand am Netzschalter:

1. Bett freiräumen, Werkzeugkopf weit oben. Luban schließen (nur eine Verbindung gleichzeitig).
2. In der App suchen und verbinden, am Touchscreen bestätigen. **Noch nicht freigeben.**
3. Rohstatus in der App ansehen: Stimmen Werkzeugkopf, `homed` und Position mit dem Touchscreen überein?
4. Referenzfahrt am Touchscreen auslösen. Welche Werte meldet die Maschine danach für X, Y, Z?
   Diese Werte als Referenzposition notieren (Paket 1.7).
5. Sind `offsetX/Y/Z` ungleich 0? Dann ist ein Arbeitsnullpunkt gesetzt; die App warnt. Erst klären,
   ob die gemeldete Position Arbeits- oder Maschinenkoordinaten sind, bevor weit gefahren wird.
6. Freigeben. Ein Schritt Z +1 mm. Bewegt sich der Querträger 1 mm nach oben und meldet die App "Ziel erreicht"?
7. Je ein Schritt X +1 mm und Y +1 mm. Richtung prüfen und mit der 3D-Ansicht vergleichen.
8. Schrittweite langsam steigern (10 mm). Erst danach die Z-Untergrenze an das montierte Werkzeug anpassen.

## Offene Fragen

- Meldet `/status` Arbeits- oder Maschinenkoordinaten, und in welche Richtung zählt Y am A350T?
- Welche Werte hat die Position direkt nach der Referenzfahrt?
- Blockiert `/execute_code`, bis die Bewegung fertig ist, oder kommt die Antwort sofort?
- Gibt es über WLAN einen sauberen Abbruch einer laufenden Bewegung? (`M410` verliert die Position.)
- Welcher Statuscode kommt bei abgelehnter Bestätigung oder abgelaufenem Token?

## Quellen

- [Luban: SstpHttpChannel.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/machine/channels/SstpHttpChannel.ts)
- [Luban: heartBeat.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/task-manager/workers/heartBeat.ts)
- [Luban: BroadcastMachineFinder.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/machine/network-discover/BroadcastMachineFinder.ts)
- [sm2uploader](https://github.com/macdylan/sm2uploader)
- [Snapmaker-Forum: Do Snapmaker 2.0 Devices Have a Webpage?](https://forum.snapmaker.com/t/do-snapmaker-2-0-devices-have-a-webpage/5455)
