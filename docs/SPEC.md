# SnapmakerPhysicalAI: specification

What it is supposed to be. The way there is in [roadmap.md](roadmap.md), details of the current phase in [phase-1.md](phase-1.md). Planned changes are GitHub issues, not part of this file.

## Goal

An AI agent looks through a camera at what lies on the work area of a Snapmaker 2.0 A350T, plans a job from it and runs it. The first goal is a drawing bot with a pen instead of the laser. A deterministic safety layer always stands between the agent and the machine.

## Principles

- **Closed command set.** The agent produces only typed commands (`Home`, `MoveTo`, `LaserOn`, …), never free G-code. Only what is modelled can be checked.
- **Everything passes the `SafetyGuard`,** whether it comes from the app or from the agent. What is rejected is never sent.
- **Simulator first.** Every job runs in the emulation before it runs on the device.
- **A human approves** every job on the real machine.

## Safety rules

They are the same for emulation and device.

| Rule | Meaning |
| --- | --- |
| Look first, then move | After connecting to the real device, movement is locked until it is approved in the app |
| Homed only | No movement without homing. The state is read from the machine, not assumed |
| Idle only | If the machine does not report `IDLE`, nothing is sent |
| Work envelope | X 0–320 mm, Y 0–350 mm, Z 0–330 mm |
| Lower Z limit | Adjustable, 20 mm by default on the real device |
| Small steps | At most 50 mm per step and 3000 mm/min |
| One at a time | The next command is sent only once the machine reports the target position |
| Target and actual | If the reported position differs from the target, the app locks movement again |
| Stop | Locks immediately and discards everything queued. The real emergency stop is the switch on the device |
| Firmware as second line | Its end stops stay active, the app never turns them off |
| Laser | Only with the laser head, with the enclosure closed and below a power limit |

## Decisions that stand

- C# and Blazor, no Node.js backend. The app has to work on a phone too: now in its browser, later perhaps as an app of its own.
- The agent is built on [LlmHarness](https://github.com/KungFuBrot/LlmHarness), not on an off-the-shelf framework.
- One session: all open browsers see and control the same machine.
- The real device must not be damaged. That comes before speed and comfort.
