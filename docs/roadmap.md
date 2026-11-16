# Roadmap

Stand: 16.11.2026. Das Projekt wird in fünf Phasen umgesetzt. Jede Phase liefert etwas, das für sich benutzbar ist.
Zielgerät ist ein Snapmaker 2.0 A350T.

| Phase | Ergebnis | Status |
|---|---|---|
| 0 | Grundgerüst: typisierte Befehle, `SafetyGuard`, Simulator, Tests | fertig |
| 1 | Steuer-App: Achsen und Bett bewegen, am echten Gerät und in einer visuellen Emulation | in Arbeit |
| 2 | Mal-Bot: Stift halten, Bild in Bahnen umwandeln, fester Ablauf | geplant |
| 3 | Stiftwechsel-System (sofern machbar) | geplant |
| 4 | Kamera zur Auswertung und Überwachung | geplant |
| 5 | Malen mit KI und Kamera | geplant |

## Phase 1 – Steuer-App mit Emulation

Details und Arbeitspakete: [phase-1.md](phase-1.md).

- Eine App, in der sich X, Y (Bett) und Z bewegen lassen: Referenzfahrt, Schritte, Fahrt auf Koordinaten.
- Zwei Ziele mit derselben Bedienung: der echte Snapmaker im WLAN und eine 3D-Emulation.
- Oberstes Ziel: **Das echte Gerät darf nicht beschädigt werden.** Jede Bewegung läuft durch die Sicherheitsschicht.

## Phase 2 – Mal-Bot mit festem Ablauf

- Stifthalter konstruieren und drucken (siehe Ideen unten).
- Neuer Werkzeugtyp `Pen` mit Befehlen `PenUp` / `PenDown` (Z-Höhen statt Laserleistung).
- Papier-Kalibrierung: Ecken des Blatts anfahren, Stiftspitze auf Papierhöhe einmessen.
- Bild umwandeln: Rasterbild → Linien (Konturen, Schraffur) oder direkt SVG → Bahnen → Befehlsliste.
- Bahnen sortieren, damit Leerfahrten kurz bleiben.
- Jeder Job läuft zuerst vollständig in der Emulation und zeigt dort das erwartete Bild, dann erst am Gerät.
- Noch ohne Kamera und KI.

## Phase 3 – Stiftwechsel

- Machbarkeit zuerst klären: Der Snapmaker hat keinen Werkzeugwechsler, der Wechsel muss rein über Achsbewegungen gehen.
- Ansatz: Stiftmagazin am Rand des Betts, Halter mit Magnet- oder Klemmaufnahme, Abstreifen und Aufnehmen durch Fahrbewegung.
- Befehl `ChangePen(slot)`; die Emulation kennt Magazinplätze und Sperrzonen.
- Mehrfarbige Bilder: Bahnen je Farbe gruppieren.

## Phase 4 – Kamera

- Kamera über dem Arbeitsbereich (USB oder IP), Bild in der App.
- Kalibrierung Kamerapixel ↔ Maschinenkoordinaten über ArUco-Marker (OpenCvSharp).
- Auswertung: Blatt erkennen (Lage, Größe), Ergebnis nach dem Malen fotografieren, Soll/Ist vergleichen.
- Überwachung: Bewegung stoppen, wenn etwas im Arbeitsraum liegt, das dort nicht hingehört.

## Phase 5 – Malen mit KI

- Agent auf Basis von [LlmHarness](https://github.com/KungFuBrot/LlmHarness); die Maschinenbefehle sind dort Werkzeuge.
- Werkzeuge: `get_state`, `capture_image`, `plan_drawing`, `simulate_job`, `execute_job` (nur nach Freigabe durch den Menschen).
- Bildeingabe an ein multimodales Modell, Ausgabe als strukturierter Malplan, nie als freier G-Code.
- Geschlossener Kreis: malen, fotografieren, bewerten, nachbessern.
- Evaluationsaufgaben mit Erfolgsquote ("Male ein Haus mittig auf das Blatt").

## Ideen und Merkzettel

Alles, was heute nicht dran ist, aber nicht verloren gehen soll.

**Stifthalter (Phase 2)**
- Federnd gelagerter Stift gleicht Unebenheiten des Papiers aus und schützt Stift und Bett bei zu tiefem Z.
- Befestigung an der Vorderseite des Werkzeugkopfs oder als eigener Adapter an der Schnellwechselplatte; ohne Umbau am Kopf.
- Halter parametrisch konstruieren (Stiftdurchmesser), damit verschiedene Stifte passen.
- Papierauflage: Platte mit Klemmen oder Magneten auf dem Bett, feste Anschlagkante als Nullpunkt.

**Bildumwandlung (Phase 2)**
- Stile: Kontur, Schraffur, Kreuzschraffur, Punktraster, eine durchgehende Linie.
- SVG-Import als einfachster Einstieg, danach Rasterbilder.
- Vorschau mit geschätzter Dauer und Stiftweg.

**Emulation**
- Stiftspur in der 3D-Ansicht mitzeichnen (das fertige Bild auf dem virtuellen Blatt).
- Kollisionskörper für Halter, Magazin und Klemmen.
- Aufzeichnen und Wiedergeben von Läufen; Zeitraffer.

**Steuerung**
- Eigenständige Smartphone-App (.NET MAUI Blazor Hybrid, Android), die ohne PC direkt mit dem Snapmaker spricht.
- PIN-Schutz für die Web-App, sobald sie im WLAN erreichbar ist.
- USB-seriell als zweite Verbindung (Marlin-G-Code), falls WLAN zu träge ist.
- Gamepad oder Tastatur zum Verfahren.
- Positionen speichern ("Parkposition", "Blattecke links vorn").
- Jobs als Datei hochladen und von der Maschine abarbeiten lassen statt Zeile für Zeile senden.

**Aus dem ursprünglichen Plan (weiter gültig, später)**
- Laser und Fräse als Werkzeuge des Agenten; die Laserregeln in `SafetyGuard` bleiben erhalten.
- Not-Aus-Befehl, der immer erlaubt ist.
- Kurzvideo und Architektur-Schaubild in der README.
