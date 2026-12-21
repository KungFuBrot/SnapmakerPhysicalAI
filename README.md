# SnapmakerPhysicalAI

**Physical AI on my own desk:** an AI agent looks through a camera at what lies on the work area of a
Snapmaker 2.0 A350T, plans a job from it (laser, CNC, print) and runs it.
A deterministic safety layer always sits between the agent and the machine.

> Status: **phase 1 in progress.** The control app runs in the emulation; the Wi-Fi connection to the real device
> is written and tested, but not yet tried on the machine. The first goal is a drawing bot
> (pen instead of laser); camera and AI follow in later phases. Plan: [docs/roadmap.md](docs/roadmap.md).
> Reference project, developed in C# / .NET 10.

## Progress

| Area | State |
|---|---|
| Done | Phase 0 (commands, `SafetyGuard`, simulator) and, in phase 1, control app, emulation and 3D view |
| Written, untested on the device | Wi-Fi connection and device discovery, tested against a mock counterpart |
| Size | about 2,600 lines of code and tests (C#, Razor, JavaScript, CSS) |
| Tests | 40 of 40 passing in GitHub Actions (29 xUnit test methods, 5 of them with several cases) |
| Next | First run on the real A350T, measure the work envelope, PIN protection |

```mermaid
flowchart LR
    subgraph harness["LlmHarness"]
        loop["AgentLoop"]
    end
    cam["Camera<br/>phase 4"] --> agent["AI agent<br/>phase 5"]
    loop -.->|"phase 5"| agent
    agent -->|"typed commands only"| guard
    browser(["Browser<br/>PC or phone"]) -->|"SignalR"| app["Control app<br/>Blazor + 3D view"]
    app --> session["MachineSession<br/>approval, target/actual"]
    session --> guard["SafeMachine + SafetyGuard<br/>checks every command"]
    guard --> emu["EmulatedMachine<br/>real time, 3D"]
    guard --> http["SnapmakerHttpConnection<br/>Wi-Fi, port 8080, token"]
    disc["SnapmakerDiscovery<br/>UDP broadcast"] --> http
    http --> device["Snapmaker 2.0 A350T<br/>never connected yet"]
    pen["Pen holder<br/>phases 2–3"] -.-> device
    class app,session,guard,emu,loop done
    class http,disc,device untested
    class cam,agent,pen planned
    classDef done fill:#00a86b,stroke:#000,color:#000
    classDef untested fill:#fff,stroke:#000,stroke-width:2px,color:#000
    classDef planned fill:#fff,stroke:#666,stroke-dasharray:5 4,color:#333
```

Green: done and tested. White with border: written, untested on the real device. Dashed: planned.
Every command to the machine goes through the `SafetyGuard`, whether it comes from the app or later from the AI agent.

### Phases

| Phase | Result | Status |
|---|---|---|
| 0 | Foundation: typed commands, `SafetyGuard`, simulator, tests | done (2026-11-10) |
| 1 | Control app: move axes and bed, on the real device and in a visual emulation | in progress |
| 2 | Drawing bot: pen holder, image to toolpaths, fixed procedure | planned |
| 3 | Pen change by axis movements (if feasible) | planned |
| 4 | Camera for evaluation and monitoring, calibration with ArUco markers | planned |
| 5 | Drawing with AI and camera, agent based on LlmHarness | planned |

### Work packages in phase 1

| No. | Package | Status |
|---|---|---|
| 1.1 | `Jog` command (relative step), rules for step size, lower Z limit, idle | done, tests pass |
| 1.2 | `EmulatedMachine`: real-time movement with feed rate, homing | done, tests pass |
| 1.3 | `SnapmakerHttpConnection` and device discovery | tests pass, untested on the device |
| 1.4 | App: connect, approval, homing, steps, move to coordinates, stop, log | done, checked in the browser against the emulation |
| 1.5 | 3D view of the machine (three.js) | done, checked in the browser (PC and phone width) |
| 1.6 | First run on the real device | open |
| 1.7 | Measure work envelope and home position and add them to the profile | open |
| 1.8 | PIN protection before the app is exposed on the Wi-Fi | open |

Details, Wi-Fi interface and open questions: [docs/phase-1.md](docs/phase-1.md) (German).

## Idea

Language models can plan, but they must not drive a laser directly. The project therefore separates strictly:

```
Camera ──► Perception ──► Agent (LLM) ──► MachineCommand ──► SafetyGuard ──► Machine
            (vision)       plans with        (small,           (rules,         (Wi-Fi / USB /
                           tools             closed            no discretion)   simulator)
                                             command set)
```

- **Closed command set:** the agent produces no free G-code, only typed commands (`Home`, `MoveTo`, `LaserOn`, …). Only what is modelled can be checked.
- **SafetyGuard:** work envelope per tool head, feed rate limits, laser only with the laser head, with the enclosure closed and below a power limit. Rejected commands never reach the machine.
- **Simulator first:** every agent run goes against `SimulatedMachine` first, which logs G-code and state.

## Project structure

| Path | Content |
|---|---|
| `src/Snapmaker.Core` | Geometry, machine profile, commands, `SafetyGuard`, `SafeMachine`, emulation, Wi-Fi connection, device discovery |
| `src/Snapmaker.App` | Control app (Blazor) for PC and phone browsers: move axes, 3D view, approval and stop |
| `src/Snapmaker.Cli` | Demo: laser a square in the simulator, a forbidden command is stopped |
| `tests/Snapmaker.Tests` | xUnit tests of the safety rules, the emulation and the connection (against a mock counterpart) |
| `docs/roadmap.md` | Phases 1 to 5 and collected ideas (German) |
| `docs/phase-1.md` | Plan, protection rules, Wi-Fi interface and first run for phase 1 (German) |

## Run

```bash
dotnet test
```

```bash
dotnet run --project src/Snapmaker.App
```

Then open `http://localhost:5350` and choose "Emulation". Before connecting to the real device for the first time,
go through the first-run list ("Erstinbetriebnahme") in [docs/phase-1.md](docs/phase-1.md).

Note for Windows: if "Smart App Control" is on, Windows blocks self-built .NET programs
("An Application Control policy has blocked this file"). The app and the tests then cannot run on that computer.

## Relation to LlmHarness

The agent is not built with an off-the-shelf framework but with my own harness from
[LlmHarness](https://github.com/KungFuBrot/LlmHarness). The machine commands are registered there as tools.
Human approval goes through the harness's permission hooks.

## History

| Date | Commit (original German message, translated) | Content |
|---|---|---|
| 2026-11-10 | M0: foundation with safety layer, simulator, tests and roadmap | Typed commands (`Home`, `MoveTo`, `LaserOn`, `LaserOff`), `SafetyGuard` with envelope and laser rules, simulator, CLI demo, tests, CI (16 files, +1,007 lines) |
| 2026-11-16 | Phase 1: control app (Blazor) with emulation and Wi-Fi connection | `Jog` and new rules, `EmulatedMachine`, Wi-Fi connection modelled on Luban, device discovery, `MachineSession`, Blazor page with 3D view, mock counterpart, phase 1 plan (24 files, +2,535 / −40 lines) |
| 2026-11-16 | Save the token before the connection counts as confirmed | Order in `MachineSession` corrected |
| 2026-11-16 | Phase 1 plan: test status from GitHub Actions entered | 40 of 40 tests passing; locally Smart App Control still blocked every start |
| 2026-11-16 | Make the control app startable: router and framework scripts | `Routes.razor` and `UseStaticWebAssets`; then checked in the browser against the emulation |

## Next

- First run on the real A350T following the eight-step list in [docs/phase-1.md](docs/phase-1.md), hand on the power switch (1.6).
- Note the home position after homing and measure the work envelope (1.7).
- PIN protection before the phone uses the app over Wi-Fi (1.8).
- To clarify on the device: does `/status` report work or machine coordinates? Does `/execute_code` block until the movement is finished?
  Is there a clean way to abort a running movement over Wi-Fi?
- Then phase 2: design the pen holder, tool type `Pen` with `PenUp` / `PenDown`, convert SVG into toolpaths.

## Safety

Laser and CNC can injure people and start fires. This project does not replace supervision: run real jobs only with safety glasses,
a closed enclosure and the emergency stop within reach.

Every movement passes these rules, in the emulation as on the device. What is rejected is never sent.

| Rule | Meaning |
|---|---|
| Look first, then move | After connecting to the real device, movement is locked until it is approved in the app |
| Homed only | No movement without homing |
| Idle only | If the machine does not report `IDLE`, nothing is sent |
| Work envelope | X 0–320 mm, Y 0–350 mm, Z 0–330 mm |
| Lower Z limit | Adjustable, 20 mm by default on the real device |
| Small steps | At most 50 mm per step and 3000 mm/min |
| One at a time | The next command is sent only once the machine reports the target position |
| Target/actual check | If the reported position differs from the target, the app locks movement again |
| Stop | Locks immediately and discards everything queued; the real emergency stop is the switch on the device |
| Firmware as second line | The firmware end stops stay active, the app never turns them off |
| Laser | Only with the laser head, with the enclosure closed and below a power limit |
