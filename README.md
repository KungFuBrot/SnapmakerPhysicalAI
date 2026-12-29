# SnapmakerPhysicalAI

**Physical AI on my own desk:** an AI agent looks through a camera at what lies on the work area of a Snapmaker 2.0 A350T, plans a job from it and runs it. A deterministic safety layer always sits between the agent and the machine.

> Status: **phase 1 in progress.** The control app runs in the emulation. On the real device, connecting, homing and single steps work over USB. The Wi-Fi connection is only tested against a mock counterpart. The first goal is a drawing bot (pen instead of laser), camera and AI follow later. C# / .NET 10.

![Control app with the emulated machine: 3D view on the left, position, approval and movement on the right](docs/images/emulation.jpg)

*The control app with the emulation. The same page controls the real device.*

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
    guard --> usb["SnapmakerSerialConnection<br/>USB"]
    disc["SnapmakerDiscovery<br/>UDP broadcast"] --> http
    http --> device["Snapmaker 2.0 A350T"]
    usb --> device
    pen["Pen holder<br/>phases 2–3"] -.-> device
    class app,session,guard,emu,usb,device,loop done
    class http,disc untested
    class cam,agent,pen planned
    classDef done fill:#00a86b,stroke:#000,color:#000
    classDef untested fill:#fff,stroke:#000,stroke-width:2px,color:#000
    classDef planned fill:#fff,stroke:#666,stroke-dasharray:5 4,color:#333
```

Green: done and tested. White with border: written, untested on the real device. Dashed: planned.

| Phase | Result | Status |
|---|---|---|
| 0 | Foundation: typed commands, `SafetyGuard`, simulator, tests | done |
| 1 | Control app: move axes and bed, on the real device and in a visual emulation | in progress |
| 2 | Drawing bot: pen holder, picture to paths, fixed procedure | planned |
| 3 | Pen change by axis movements (if feasible) | planned |
| 4 | Camera for evaluation and monitoring | planned |
| 5 | Drawing with AI and camera, agent based on [LlmHarness](https://github.com/KungFuBrot/LlmHarness) | planned |

## Pen holder

The first tool for the drawing bot: a printed head with a pen that can give way upwards. Designed, not printed yet. Parts, pictures and open points: [docs/pen-holder.md](docs/pen-holder.md).

<img src="docs/images/pen-holder.png" alt="CAD picture of the pen holder with a pen" width="560">

## Idea

Language models can plan, but they must not drive a laser directly. So the agent only gets a small set of typed commands instead of free G-code, a set of fixed rules checks each one, and every job runs in the simulator first.

## Run

```bash
dotnet test
dotnet run --project src/Snapmaker.App
```

Then open `http://localhost:5350` and choose "Emulation". Before connecting to the real device for the first time, go through the [first-run list](docs/phase-1.md#first-run-on-the-real-device).

If "Smart App Control" is on, Windows blocks self-built .NET programs, and neither app nor tests can run.

## Safety

Laser and CNC can injure people and start fires. This project does not replace supervision: run real jobs only with safety glasses, a closed enclosure and the emergency stop within reach.

## More

- [docs/SPEC.md](docs/SPEC.md): goal, principles and all safety rules
- [docs/roadmap.md](docs/roadmap.md): phases and ideas
- [docs/pen-holder.md](docs/pen-holder.md): printed holder for the pen
- [docs/phase-1.md](docs/phase-1.md): structure, Wi-Fi interface, open questions
