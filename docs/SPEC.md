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
| Idle only | If the machine does not report `IDLE`, nothing is sent. Exception USB, see below |
| USB: no job | The firmware does not report a touchscreen job over USB. Each approval needs the human to confirm that no job runs, and a movement the app did not command locks movement again. A job that is standing still goes unnoticed |
| Work envelope | X 0–320 mm, Y 0–350 mm, Z 0–330 mm. On the real device, homing in the app reads the home position and shifts the envelope to it: at most that length from the end stop (X at the low end, Y and Z at the high end), Y and Z never below 0. Not adopted: a set work origin, or a position that does not fit the end stops (X -40 to 10; Y and Z at most 100 mm below and 10 mm above the nominal size, because dual extruder and kits shorten the travel) |
| New tool head, home again | If the machine reports another tool head than at the last homing (or at connecting), movement locks and only homing is allowed. Every head has its own offset |
| No tool head (pen holder), USB only | If the firmware reports no head (`UNKNOWN`), each approval needs the human to confirm that really none is mounted, because a head with a loose cable reports the same. Only a homing done in the app counts. A head with an unknown name stays locked. Over Wi-Fi it is not known what the machine reports without a head, so do not use the pen holder there yet |
| Lower Z limit | Adjustable, 20 mm by default on the real device. As soon as no tool head is reported it is raised to at least 100 mm, because the app does not know the length of the pen |
| Small steps | At most 50 mm per step and 3000 mm/min |
| One at a time | The next command is sent only once the machine reports the target position |
| Target and actual | If the reported position differs from the target, the app locks movement again |
| Withdrawn approval | However approval is lost (checkbox, stop, target and actual differ, connection lost, tool head changed, movement from outside), the running command is aborted: at most the current step is finished, no further one follows. A new approval does not resume it |
| Stop | Locks immediately and discards everything queued. The real emergency stop is the switch on the device |
| Firmware as second line | Its end stops stay active, the app never turns them off |
| Laser | Only with the laser head, with the enclosure closed and below a power limit |

## Decisions that stand

- C# and Blazor, no Node.js backend. The app has to work on a phone too: now in its browser, later perhaps as an app of its own.
- The agent is built on [LlmHarness](https://github.com/KungFuBrot/LlmHarness), not on an off-the-shelf framework.
- One session: all open browsers see and control the same machine.
- The real device must not be damaged. That comes before speed and comfort.
