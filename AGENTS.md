# Working on SnapmakerPhysicalAI

C# / .NET 10. A control app (Blazor) and later an AI agent move a Snapmaker 2.0 A350T. **Laser and CNC can injure people and start fires: safety comes before everything else.**

## Read first, only what you need

- [docs/SPEC.md](docs/SPEC.md): goal, safety rules, decisions that stand
- [docs/roadmap.md](docs/roadmap.md): the five phases and collected ideas
- [docs/phase-1.md](docs/phase-1.md): structure of the app, Wi-Fi interface, work packages, first run on the real device

| Path | Content |
| --- | --- |
| `src/Snapmaker.Core` | Geometry, machine profile, commands, `SafetyGuard`, `SafeMachine`, emulation, Wi-Fi connection, device discovery. No user interface |
| `src/Snapmaker.App` | Control app, page `Components/ControlPage.razor`, 3D view in `wwwroot/view.js` |
| `src/Snapmaker.Cli` | Demo in the simulator |
| `tests/Snapmaker.Tests` | Safety rules, emulation, connection against a mock counterpart |

## Commands

| Command | Purpose |
| --- | --- |
| `dotnet test` | All tests, after every change |
| `dotnet run --project src/Snapmaker.App` | App on http://localhost:5350, choose "Emulation" |

## Rules

- Never connect to the real machine or move it. Only the owner does that, with a hand on the power switch.
- Every command goes through `SafeMachine` and `SafetyGuard`. No way around them, no free G-code.
- Safety rules are only loosened with the owner's yes, and never without a test.
- The end stops of the firmware stay active.
- Whatever was only tested against the mock counterpart is called "untested on the device".
- The app has no login yet. Do not make it reachable in the network by default.
- The interface token never goes into the repository. No other private data either, commit with a GitHub noreply address.
- User interface and code comments are German, docs are English and short.
- New ideas go into `docs/roadmap.md` or an issue. When behaviour changes, update `docs/SPEC.md` in the same change.
- Every pull request says what was tested automatically and ends with a checklist "before merging" for the owner: small steps to tick off, each with the expected result and the German text shown in the app. Device steps start with the safe preparation. If nothing needs testing by hand, say so.
- Push only after the owner has said yes.
