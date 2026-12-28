using System.Globalization;
using System.Text.RegularExpressions;
using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Connection;

/// <summary>
/// USB-Verbindung zum Snapmaker 2.0 (Marlin-G-Code, Formate aus Snapmaker2-Controller, siehe docs/phase-1.md).
/// Am echten Gerät noch nicht erprobt. Alles Unklare führt zum vorsichtigeren Wert oder zum Fehler.
/// Die Firmware meldet über USB nicht, ob ein Auftrag vom Touchscreen läuft. Als Ersatz gilt eine
/// Positionsänderung ohne eigenen Befehl als fremde Bewegung (<see cref="TakeExternalMovement"/>).
/// Ein gerade stillstehender Auftrag bleibt damit unerkannt.
/// </summary>
public sealed partial class SnapmakerSerialConnection(ISerialLink link) : IDeviceConnection
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(5);
    // M1005 fragt jedes Modul einzeln nach seiner Version.
    private static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MoveTimeout = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _executing;
    private volatile bool _broken;
    private int _externalMovement;
    private MachineState? _last;
    private Position? _resting;

    public string? Series => null;

    public int? HeadType => null;

    public string? LastRawStatus { get; private set; }

    /// <summary>Kits, wie sie am Touchscreen eingestellt sind. Wird einmal je Verbindung gelesen.</summary>
    public IReadOnlyList<string>? Kits { get; private set; }

    /// <summary>Wurde seit dem letzten Aufruf eine fremde Bewegung bemerkt?</summary>
    public bool TakeExternalMovement() => Interlocked.Exchange(ref _externalMovement, 0) == 1;

    public async Task<MachineState?> TryGetStateAsync(CancellationToken ct = default)
    {
        // Während einer eigenen Fahrt wartet die Leitung auf M400: nicht anstellen, sondern "läuft" melden.
        if (_executing && _last is { } moving)
            return moving with { Activity = MachineActivity.Running };

        await _gate.WaitAsync(ct);
        try
        {
            Kits ??= await Task.Run(() => ParseKits(Exchange("M1005", InfoTimeout)), ct);
            var lines = await Task.Run(() =>
                new[] { "M1006", "M1007", "M114", "M1010" }
                    .SelectMany(code => Exchange(code, QueryTimeout)).ToList(), ct);
            LastRawStatus = string.Join('\n', lines);
            var state = ParseState(lines);

            if (_resting is { } before && before.DistanceTo(state.Position) > 0.05)
            {
                Interlocked.Exchange(ref _externalMovement, 1);
                state = state with { Activity = MachineActivity.Running };
            }
            _resting = state.Position;
            return _last = state;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<MachineState> GetStateAsync(CancellationToken ct = default) =>
        await TryGetStateAsync(ct)
        ?? throw new MachineConnectionException("Die Maschine meldet noch keinen Zustand.");

    public async Task ExecuteAsync(MachineCommand command, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            _executing = true;
            var codes = command.ToGCode().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            // "ok" auf G1 heißt nur "eingereiht"; erst M400 meldet, dass die Achsen stehen.
            if (command is Home or MoveTo or Jog)
                codes.Add("M400");
            // Ab hier nicht abbrechen: Halb gesendet bliebe die Maschine z. B. im relativen Modus,
            // und eine laufende Bewegung beendet die Firmware ohnehin.
            await Task.Run(() =>
            {
                foreach (var code in codes)
                    Exchange(code, MoveTimeout);
            }, CancellationToken.None);
        }
        finally
        {
            _resting = null;
            _executing = false;
            _gate.Release();
        }
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        _broken = true;
        link.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Sendet eine Zeile und sammelt die Antwort bis zum "ok".</summary>
    private List<string> Exchange(string code, TimeSpan timeout)
    {
        // Nach einem Fehler ist offen, zu welchem Befehl das nächste "ok" gehört: nur neu verbinden hilft.
        if (_broken)
            throw new MachineConnectionException("Die USB-Verbindung ist gestört. Bitte trennen und neu verbinden.");
        try
        {
            link.DiscardInput();
            link.WriteLine(code);
            var lines = new List<string>();
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                var rest = deadline - DateTime.UtcNow;
                if (rest < TimeSpan.FromMilliseconds(1))
                    throw new TimeoutException();
                var line = link.ReadLine(rest).Trim();
                if (OkLine().IsMatch(line))
                    return lines;
                if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("uart lock", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("emergency stop", StringComparison.OrdinalIgnoreCase))
                    throw new MachineConnectionException($"Maschine meldet bei \"{code}\": {line}");
                lines.Add(line);
            }
        }
        catch (Exception ex)
        {
            _broken = true;
            throw ex switch
            {
                MachineConnectionException => ex,
                TimeoutException => new MachineConnectionException($"Keine Antwort über USB auf \"{code}\".", ex),
                _ => new MachineConnectionException($"USB-Fehler bei \"{code}\": {ex.Message}", ex),
            };
        }
    }

    /// <summary>Liest die Kits aus der Antwort von M1005.</summary>
    public static IReadOnlyList<string> ParseKits(IReadOnlyList<string> lines)
    {
        var kits = new List<string>();
        if (lines.Any(l => l.Contains("quick_change_kit")))
            kits.Add("Schnellwechsel-Kit");
        if (lines.Any(l => l.Contains("reinforcement_kit")))
            kits.Add("Verstärkungs-Kit");
        return kits;
    }

    /// <summary>Liest die Antworten von M1006, M1007, M114 und M1010.</summary>
    public static MachineState ParseState(IReadOnlyList<string> lines)
    {
        string? Value(string key) =>
            lines.FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase))
                ?[(key.Length + 1)..].Trim();

        double Number(string key, double fallback) =>
            double.TryParse(Value(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        var head = Value("Tool Head");
        var homed = Value("Homed");
        var position = lines.Select(l => PositionLine().Match(l)).FirstOrDefault(m => m.Success);
        if (head is null || homed is null || position is null)
            throw new MachineConnectionException("Die Statusantwort der Maschine ist unvollständig.");

        double Axis(int group) => double.Parse(position.Groups[group].Value, CultureInfo.InvariantCulture);

        // Die 200-W-Fräse schreibt ihren Namen über das Logbuch der Firmware, nicht zwingend in dieselbe Zeile.
        Toolhead? toolhead =
            head.Contains("LASER") ? Toolhead.Laser
            : head.Contains("CNC") || lines.Any(l => l.Contains("200W CNC")) ? Toolhead.Cnc
            : head == "3DP" ? Toolhead.Printer3D
            : null;

        string? model = toolhead switch
        {
            // "3DP" steht für beide Druckköpfe; nur der Dual-Extruder nennt zusätzlich Werte je Düse.
            Toolhead.Printer3D => lines.Any(l => l.StartsWith("hotend_type") || l.Contains("Hotend offsets"))
                ? "Dual-Extruder" : "Druckkopf",
            Toolhead.Cnc => lines.Any(l => l.Contains("200W CNC")) ? "Fräse 200 W" : "Fräse",
            Toolhead.Laser => head switch
            {
                "LASER" => "Laser 1,6 W",
                "10W LASER" => "Laser 10 W",
                "20W LASER" => "Laser 20 W",
                "40W LASER" => "Laser 40 W",
                "2W RED LASER" => "Laser 2 W",
                _ => head,
            },
            _ => null,
        };

        // Ohne eindeutige Meldung gilt die Tür als offen, damit der Laser gesperrt bleibt.
        bool closed = Value("Enclosure online") == "On" && Value("Enclosure door") == "Closed";

        return new MachineState(
            toolhead ?? Toolhead.Printer3D,
            IsHomed: homed == "YES",
            Position: new Position(Axis(1), Axis(2), Axis(3)),
            LaserPowerPercent: Value("Current Status") == "ON" ? Number("Current Power", 100) : 0,
            EnclosureClosed: closed)
        {
            // Unbekannter Kopf: nichts bewegen.
            ToolheadModel = model,
            EnclosurePresent = Value("Enclosure online") switch { "On" => true, "Off" => false, _ => null },
            Activity = toolhead is null ? MachineActivity.Unknown : MachineActivity.Idle,
            OriginOffset = new Position(
                Number("Origin offset X", 0), Number("Origin offset Y", 0), Number("Origin offset Z", 0)),
        };
    }

    [GeneratedRegex(@"^ok\b")]
    private static partial Regex OkLine();

    [GeneratedRegex(@"^X:\s*(-?\d+(?:\.\d+)?)\s*Y:\s*(-?\d+(?:\.\d+)?)\s*Z:\s*(-?\d+(?:\.\d+)?)")]
    private static partial Regex PositionLine();
}
