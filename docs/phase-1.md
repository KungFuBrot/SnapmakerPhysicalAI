# Phase 1: control app with emulation

An app that moves the axes of the Snapmaker 2.0 A350T. The same controls work for the real device over Wi-Fi and for a 3D emulation. **The real device must not be damaged.** The safety rules are in [SPEC.md](SPEC.md#safety-rules).

## Structure

```
Browser on PC or phone (Blazor page, 3D view)
        │  SignalR
Snapmaker.App  ── MachineSession ── SafeMachine ── SafetyGuard
                                         │
                      ┌──────────────────┴──────────────────┐
              EmulatedMachine                      SnapmakerHttpConnection
          (moves in real time)                   (Wi-Fi, port 8080, like Luban)
```

- `src/Snapmaker.Core`: commands, rules, emulation, Wi-Fi connection, device discovery. No user interface.
- `src/Snapmaker.App`: Blazor app, interactive on the server. `ControlPage.razor` talks directly to `MachineSession`, there is no HTTP API of its own. Only the 3D view is JavaScript (`wwwroot/view.js`, three.js).
- The 3D view always shows the position that the connected machine reports, be it emulation or device.
- There is exactly one session: all open browsers see and control the same machine.

## USB interface

Second way to the same device: the USB port of the controller, a serial port with 115200 baud (Windows may need the CH340 driver). Only one program can hold the port, so close Luban. `SnapmakerSerialConnection` follows the source of [Snapmaker2-Controller](https://github.com/Snapmaker/Snapmaker2-Controller). On the device (2026-12-28): connecting, reading the state and homing work, single steps are not confirmed yet.

| Purpose | Code |
|---|---|
| Tool head, laser power. Dual extruder also reports `3DP`, recognised by its values per nozzle | `M1006` |
| Kits as set on the touchscreen, once per connection | `M1005` |
| Homed, origin offset | `M1007` |
| Position (planned target, not live) | `M114` |
| Enclosure door | `M1010` |
| Wait until the axes stand still | `M400`, sent after every movement |

No query for a running touchscreen job was found, see the rule in [SPEC.md](SPEC.md#safety-rules). Open: does opening the port reset the controller, and does the touchscreen get in the way during a job?

## Phone

- **Now:** the app runs on the PC, the phone opens it in its browser in the same Wi-Fi. Start it with `dotnet run --project src/Snapmaker.App --urls http://0.0.0.0:5350` and open `http://<address of the PC>:5350`. Without `--urls` only the PC reaches it.
- **Careful:** the app has no login. Whoever is in the Wi-Fi and knows the address can move the machine. It needs a PIN before it stays in the network (package 1.8).
- **Later, without a PC:** a pure browser app cannot talk to the Snapmaker (neither the UDP search nor the HTTP interface can be reached from a browser). The way is a .NET MAUI Blazor Hybrid app for Android that uses the same Razor page and `Snapmaker.Core`. The components then move into a Razor class library.

## Axes of the A350T

| Axis | What moves | Range |
|---|---|---|
| X | Tool head on the cross beam, left and right | 0 to 320 mm |
| Y | The bed, forwards and backwards | 0 to 350 mm |
| Z | Cross beam on both towers, up and down | 0 to 330 mm |

Why the lower Z limit exists: it protects bed and tool as long as the real length of the tool has not been measured. A single movement that is already running (at most 50 mm) is finished by the firmware, even after a stop. The comparison of target and actual position catches wrong assumptions about the coordinate system.

## Wi-Fi interface of the Snapmaker 2.0

Not officially documented. This comes from the source code of Snapmaker Luban (`SstpHttpChannel.ts`, `heartBeat.ts`, `BroadcastMachineFinder.ts`) and the tool sm2uploader. Base: `http://<IP>:8080/api/v1`.

| Purpose | Call | Notes |
|---|---|---|
| Search | UDP broadcast `discover` to port 20054 | Answer `Name@IP\|model:…\|status:…` |
| Connect | `POST /connect`, form field `token` (empty the first time) | Answer has `token`, `series`, `headType` |
| Confirmation | Repeat `GET /status?token=…` | `204` = waits for "Yes" on the touchscreen, `200` = connected |
| State | `GET /status?token=…` every 2 s | Fields such as `status`, `x`, `y`, `z`, `homed`, `offsetX/Y/Z` |
| G-code | `POST /execute_code`, fields `token`, `code` | One line per call |
| Enclosure | `GET /enclosure?token=…` | `isReady`, `isDoorEnabled`, `led`, `fan` |
| Disconnect | `POST /disconnect`, field `token` | |

`headType`: 1 print head, 2 CNC, 3 laser 1.6 W, 4 laser 10 W, 5 dual extruder, 6 laser 20 W, 7 laser 40 W, 8 CNC 200 W, 9 laser 2 W.

The token is stored under `%LOCALAPPDATA%\SnapmakerPhysicalAI`, so that the confirmation on the touchscreen is only needed once. It is never in the repository.

## Work packages

| No. | Package | Status |
|---|---|---|
| 1.1 | Command `Jog` (relative step), rules for step size, lower Z limit, idle | done, tests pass |
| 1.2 | `EmulatedMachine`: movement in real time with feed rate, homing | done, tests pass |
| 1.3 | `SnapmakerHttpConnection` and device discovery | tests pass, untested on the device |
| 1.4 | App: connect, approval, homing, steps, move to coordinates, stop, log | done, checked in the browser against the emulation |
| 1.5 | 3D view of the machine | done, checked in the browser (PC and phone width) |
| 1.6 | First run on the real device (list below) | open |
| 1.7 | Measure work envelope and home position and add them to the profile | home measured: X -32, Y 308, Z 269.84 (dual extruder, quick swap kit, bracing kit); the app reads it after homing. Envelope open |
| 1.8 | PIN protection before the app is reachable over Wi-Fi | open |
| 1.9 | `SnapmakerSerialConnection` (USB) | tests pass, connecting and homing work on the device, steps open |

## Smart App Control

Windows "Smart App Control" blocks self-built .NET programs ("An Application Control policy has blocked this file"). With it switched on, the project can be built but not started.

## First run on the real device

The code for the real device has tests against a mock counterpart, but no run on the machine. So go in this order, with a hand on the power switch:

1. Clear the bed, tool head far up. Close Luban (only one connection at a time).
2. Connect in the app: over Wi-Fi search, connect and confirm on the touchscreen; over USB choose the COM port and check that no job runs. **Do not approve movement yet.**
3. Look at the raw state in the app: do tool head, `homed` and position agree with the touchscreen?
4. Start homing on the touchscreen. Which values does the machine report for X, Y, Z afterwards? Note them as the home position (package 1.7).
5. Are `offsetX/Y/Z` not 0? Then a work origin is set, and the app warns. First find out whether the reported position is in work or machine coordinates, before moving far.
6. Approve movement. One step Z +1 mm. Does the cross beam move up 1 mm, and does the app report that the target was reached?
7. One step each of X +1 mm and Y +1 mm. Check the direction and compare it with the 3D view.
8. Raise the step size slowly (10 mm). Only then adapt the lower Z limit to the mounted tool.

## Open questions

- Does `/status` report work or machine coordinates, and in which direction does Y count on the A350T?
- Does `/execute_code` block until the movement is finished, or does the answer come at once?
- Is there a clean way to abort a running movement over Wi-Fi? (`M410` loses the position.)
- Which status code comes when the confirmation is refused or the token has expired?

## Sources

- [Luban: SstpHttpChannel.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/machine/channels/SstpHttpChannel.ts)
- [Luban: heartBeat.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/task-manager/workers/heartBeat.ts)
- [Luban: BroadcastMachineFinder.ts](https://github.com/Snapmaker/Luban/blob/main/src/server/services/machine/network-discover/BroadcastMachineFinder.ts)
- [sm2uploader](https://github.com/macdylan/sm2uploader)
- [Snapmaker forum: Do Snapmaker 2.0 Devices Have a Webpage?](https://forum.snapmaker.com/t/do-snapmaker-2-0-devices-have-a-webpage/5455)
