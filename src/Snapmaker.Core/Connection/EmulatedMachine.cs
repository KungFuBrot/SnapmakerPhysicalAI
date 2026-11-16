using System.Diagnostics;
using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Connection;

/// <summary>
/// Emulation mit Zeitverhalten: Bewegungen dauern so lange, wie Strecke und Vorschub vorgeben,
/// und die gemeldete Position läuft währenddessen mit. Grundlage für die 3D-Ansicht.
/// </summary>
public sealed class EmulatedMachine(
    MachineProfile profile,
    Toolhead toolhead = Toolhead.Printer3D,
    double speedFactor = 1) : IMachineConnection
{
    private const double HomingFeedrate = 3000;

    private readonly object _lock = new();
    private readonly List<string> _gcode = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Vor der Referenzfahrt kennt eine echte Maschine ihre Position nicht; hier steht sie irgendwo im Raum.
    private Position _from = new(140, 120, 150);
    private Position _to = new(140, 120, 150);
    private double _startSeconds;
    private double _durationSeconds;
    private bool _homed;
    private bool _moving;

    public IReadOnlyList<string> GCodeLog
    {
        get { lock (_lock) return _gcode.ToArray(); }
    }

    public Task<MachineState> GetStateAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult(new MachineState(toolhead, _homed, CurrentPosition(), 0, EnclosureClosed: true)
            {
                Activity = MachineActivity.Idle,
            });
        }
    }

    public async Task ExecuteAsync(MachineCommand command, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_moving)
                throw new InvalidOperationException("Die Emulation führt bereits einen Befehl aus.");
            _moving = true;
            _gcode.Add(command.ToGCode());
        }

        try
        {
            switch (command)
            {
                case Home:
                    var home = profile.HomePosition;
                    // Wie die echte Maschine: erst Z frei fahren, dann X und Y.
                    await TravelAsync(p => p with { Z = home.Z }, HomingFeedrate, ct);
                    await TravelAsync(_ => home, HomingFeedrate, ct);
                    lock (_lock) _homed = true;
                    break;
                case MoveTo move:
                    await TravelAsync(_ => move.Target, move.FeedrateMmPerMin, ct);
                    break;
                case Jog jog:
                    await TravelAsync(jog.From, jog.FeedrateMmPerMin, ct);
                    break;
            }
        }
        finally
        {
            lock (_lock)
            {
                // Bei Abbruch bleibt die Maschine dort stehen, wo sie gerade ist.
                _from = _to = CurrentPosition();
                _durationSeconds = 0;
                _moving = false;
            }
        }
    }

    private async Task TravelAsync(Func<Position, Position> target, double feedrate, CancellationToken ct)
    {
        double seconds;
        lock (_lock)
        {
            _from = CurrentPosition();
            _to = target(_from);
            seconds = _from.DistanceTo(_to) / feedrate * 60 / speedFactor;
            _startSeconds = _clock.Elapsed.TotalSeconds;
            _durationSeconds = seconds;
        }

        if (seconds > 0)
            await Task.Delay(TimeSpan.FromSeconds(seconds), ct);

        lock (_lock)
        {
            _from = _to;
            _durationSeconds = 0;
        }
    }

    private Position CurrentPosition()
    {
        if (_durationSeconds <= 0)
            return _to;
        double t = Math.Clamp((_clock.Elapsed.TotalSeconds - _startSeconds) / _durationSeconds, 0, 1);
        return new Position(
            _from.X + (_to.X - _from.X) * t,
            _from.Y + (_to.Y - _from.Y) * t,
            _from.Z + (_to.Z - _from.Z) * t);
    }
}
