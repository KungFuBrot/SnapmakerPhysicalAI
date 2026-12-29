# Roadmap

As of 2026-12-29. Five phases, each delivers something that is useful on its own. The target is a Snapmaker 2.0 A350T.

| Phase | Result | Status |
|---|---|---|
| 0 | Foundation: typed commands, `SafetyGuard`, simulator, tests | done |
| 1 | Control app: move axes and bed, on the real device and in a visual emulation | in progress |
| 2 | Drawing bot: hold a pen, turn a picture into paths, fixed procedure | planned |
| 3 | Pen changer (if feasible) | planned |
| 4 | Camera for evaluation and monitoring | planned |
| 5 | Drawing with AI and camera | planned |

## Phase 1: control app with emulation

Details and work packages: [phase-1.md](phase-1.md).

- One app that moves X, Y (bed) and Z: homing, steps, moving to coordinates.
- Same controls for the real Snapmaker (Wi-Fi or USB) and a 3D emulation.
- First of all: **the real device must not be damaged.** Every movement goes through the safety layer.

## Phase 2: drawing bot with a fixed procedure

- Design and print a pen holder: a head of its own on a spare Quick Swap plate, the dual extruder comes off. Pen about 14 mm thick, no bought spring.
- Move without a tool head over USB: built, tests pass, untested on the device (rules in [SPEC.md](SPEC.md#safety-rules)). According to the firmware source `G28` works without a head. Open: what the machine reports over Wi-Fi without a head.
- New tool type `Pen` with the commands `PenUp` and `PenDown` (Z heights instead of laser power).
- Calibration in the app, before the first line:
  - The firmware switches its bed levelling on only with a print head (`G28.cpp`), so the pen head gets no compensation from it.
  - Height: lower the pen in small steps until it touches the paper, at the four corners and the middle of the sheet. The app fits a plane through the points and draws relative to it.
  - Reject the calibration if the points do not fit a plane, or if the difference is larger than the free travel of the pen.
  - Position: draw a small cross and measure it, that gives the offset of the pen tip in X and Y.
  - The lower Z limit then follows the measured plane instead of a fixed value. Also a safety rule, so only with the owner's yes.
  - Measure again after every change of pen, paper or plate. One point is enough for a new pen.
- Turn a picture into lines (outlines, hatching), or directly SVG → paths → list of commands.
- Sort the paths, so that empty moves stay short.
- Every job first runs completely in the emulation and shows the expected picture there.
- No camera and no AI yet.

## Phase 3: pen changer

- Feasibility first: the Snapmaker has no tool changer, so it has to work with axis movements alone.
- Idea: every pen stays in its own cartridge with the same outside shape. The machine changes cartridges, never bare pens, so pens of different thickness do not matter.
- A gauge sets the tip of each pen to the same depth in its cartridge. Then a change needs no new height calibration, or only one check point.
- A magazine at the edge of the bed holds the cartridges. Picking up and putting down works by moving alone: magnets or a latch hold the cartridge, a fork in the magazine pulls it off.
- Steps: change by hand first, then one slot, then several. Try it empty and slowly before a pen is in it.
- After each change, check that the cartridge is really there (first by a human, later by camera or switch).
- Command `ChangePen(slot)`. The emulation knows the slots and forbidden zones.
- Pictures with several colours: group the paths by colour.

## Phase 4: camera

- Camera above the work area (USB or IP), picture in the app.
- Calibration between camera pixels and machine coordinates with ArUco markers (OpenCvSharp).
- Evaluation: find the sheet (position, size), photograph the result, compare it with the plan.
- Monitoring: stop when something lies in the work area that does not belong there.

## Phase 5: drawing with AI

- Agent based on [LlmHarness](https://github.com/KungFuBrot/LlmHarness), the machine commands are tools there.
- Tools: `get_state`, `capture_image`, `plan_drawing`, `simulate_job`, `execute_job` (only after approval by a human).
- Pictures go to a multimodal model, a structured drawing plan comes back, never free G-code.
- Closed loop: draw, photograph, judge, improve.
- Evaluation tasks with a success rate ("Draw a house in the middle of the sheet").

## Ideas

Nothing here is due today, but it should not get lost.

**Pen holder (phase 2)**
- A pen that can give way upwards (own weight, rubber band or spring) evens out the paper and protects pen and bed when Z is too low.
- Parametric design (pen diameter), so that different pens fit.
- Paper support: a plate with clamps or magnets on the bed, with a fixed edge as zero.

**Turning pictures into paths (phase 2)**
- Styles: outline, hatching, cross-hatching, dots, one continuous line.
- SVG import as the easiest start, then raster pictures.
- Preview with estimated time and length of the pen's way.

**Emulation**
- Draw the pen's trace in the 3D view (the finished picture on the virtual sheet).
- Collision bodies for holder, magazine and clamps.
- Record and replay runs, time lapse.

**Control**
- A phone app of its own (.NET MAUI Blazor Hybrid, Android) that talks to the Snapmaker without a PC.
- PIN protection for the web app as soon as it can be reached over Wi-Fi.
- Over USB: find a way to ask the firmware whether a touchscreen job runs (screen protocol).
- Gamepad or keyboard for moving.
- Save positions ("parking position", "front left corner of the sheet").
- Upload jobs as a file and let the machine work through them, instead of sending line by line.

**From the first plan (still valid, later)**
- Laser and CNC as tools of the agent. The laser rules in `SafetyGuard` stay.
- An emergency stop command that is always allowed.
- Short video for the README.
