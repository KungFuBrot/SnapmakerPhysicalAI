using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Safety;

public sealed record SafetyVerdict(bool Allowed, string Reason)
{
    public static SafetyVerdict Ok { get; } = new(true, "ok");

    public static SafetyVerdict Deny(string reason) => new(false, reason);
}

/// <summary>
/// Deterministische Prüfschicht zwischen Planung (Mensch oder KI) und Maschine.
/// Sie kennt keine Absicht, nur Regeln: Was gegen eine Regel verstößt, wird abgelehnt.
/// </summary>
public sealed class SafetyGuard(MachineProfile profile)
{
    // Toleranz für Rundung der gemeldeten Position, damit ein Schritt exakt bis an die Grenze erlaubt bleibt.
    private const double Epsilon = 1e-6;

    public MachineProfile Profile { get; } = profile;

    public SafetyVerdict Evaluate(MachineState state, MachineCommand command) => command switch
    {
        LaserOff => SafetyVerdict.Ok,
        Home => CheckIdle(state) ?? CheckNoToolhead(state) ?? SafetyVerdict.Ok,
        MoveTo move => CheckMove(state, move.Target, move.FeedrateMmPerMin),
        Jog jog => CheckJog(state, jog),
        LaserOn laser => CheckLaser(state, laser),
        _ => SafetyVerdict.Deny($"Unbekannter Befehl {command.GetType().Name}."),
    };

    private static SafetyVerdict? CheckIdle(MachineState state) =>
        state.Activity == MachineActivity.Idle
            ? null
            : SafetyVerdict.Deny($"Maschine ist nicht im Leerlauf ({state.Activity}).");

    /// <summary>Ablehnung, wenn ein anderer Kopf montiert ist als bei der letzten Referenzfahrt.</summary>
    public SafetyVerdict? CheckToolhead(MachineState state) =>
        Profile.HomedToolheadModel is { } homed && state.ToolheadModel is { } mounted && mounted != homed
            ? SafetyVerdict.Deny($"Werkzeugkopf gewechselt ({homed} → {mounted}). Zuerst Home ausführen.")
            : null;

    /// <summary>Ablehnung, wenn kein Kopf gemeldet wird und das niemand bestätigt hat.</summary>
    private SafetyVerdict? CheckNoToolhead(MachineState state) =>
        state.Toolhead == Toolhead.None && !Profile.NoToolheadConfirmed
            ? SafetyVerdict.Deny("Kein Werkzeugkopf gemeldet. Erst bestätigen, dass wirklich keiner montiert ist.")
            : null;

    private SafetyVerdict CheckJog(MachineState state, Jog jog)
    {
        double max = Profile.MaxJogStepMm;
        if (!double.IsFinite(jog.Dx) || !double.IsFinite(jog.Dy) || !double.IsFinite(jog.Dz))
            return SafetyVerdict.Deny("Schritt enthält keinen gültigen Zahlenwert.");
        if (jog.Distance < Epsilon)
            return SafetyVerdict.Deny("Schritt hat die Länge 0.");
        if (Math.Abs(jog.Dx) > max + Epsilon || Math.Abs(jog.Dy) > max + Epsilon || Math.Abs(jog.Dz) > max + Epsilon)
            return SafetyVerdict.Deny($"Schritt ist größer als {max} mm je Achse.");
        return CheckMove(state, jog.From(state.Position), jog.FeedrateMmPerMin);
    }

    private SafetyVerdict CheckMove(MachineState state, Position target, double feedrate)
    {
        if (CheckIdle(state) is { } busy)
            return busy;
        if (CheckNoToolhead(state) is { } unconfirmed)
            return unconfirmed;
        if (!state.IsHomed)
            return SafetyVerdict.Deny("Maschine ist nicht referenziert. Zuerst Home ausführen.");
        if (CheckToolhead(state) is { } changed)
            return changed;
        // Eine ältere Referenzfahrt kann noch zu einem abgenommenen Kopf mit anderem Versatz gehören.
        if (state.Toolhead == Toolhead.None && Profile.HomeReference is null)
            return SafetyVerdict.Deny("Ohne Werkzeugkopf gilt nur eine Referenzfahrt aus der App. Zuerst Home ausführen.");
        if (!(feedrate > 0) || feedrate > Profile.MaxFeedrateMmPerMin)
            return SafetyVerdict.Deny(
                $"Vorschub {feedrate} mm/min liegt außerhalb von 0 bis {Profile.MaxFeedrateMmPerMin}.");
        var bounds = Profile.BoundsFor(state.Toolhead);
        if (!bounds.Contains(Round(target)))
            return SafetyVerdict.Deny($"Ziel {target} liegt außerhalb des Arbeitsraums für {state.Toolhead} ({bounds}).");
        // Nach oben darf man die Sperrzone immer verlassen; hinein oder tiefer hinein nicht.
        if (target.Z < Profile.MinZMm - Epsilon && target.Z < state.Position.Z - Epsilon)
            return SafetyVerdict.Deny($"Ziel Z{target.Z:0.###} liegt unter der Z-Untergrenze von {Profile.MinZMm} mm.");
        return SafetyVerdict.Ok;
    }

    private static Position Round(Position p) =>
        new(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4));

    private SafetyVerdict CheckLaser(MachineState state, LaserOn laser)
    {
        if (state.Toolhead != Toolhead.Laser)
            return SafetyVerdict.Deny($"Laser angefordert, montiert ist aber {state.Toolhead}.");
        if (!state.EnclosureClosed)
            return SafetyVerdict.Deny("Gehäuse ist offen. Laser nur bei geschlossenem Gehäuse.");
        if (!state.IsHomed)
            return SafetyVerdict.Deny("Maschine ist nicht referenziert.");
        if (CheckToolhead(state) is { } changed)
            return changed;
        if (laser.PowerPercent <= 0 || laser.PowerPercent > Profile.MaxLaserPowerPercent)
            return SafetyVerdict.Deny(
                $"Laserleistung {laser.PowerPercent} % liegt außerhalb von 0 bis {Profile.MaxLaserPowerPercent} %.");
        return SafetyVerdict.Ok;
    }
}

public sealed class SafetyViolationException(MachineCommand command, string reason)
    : InvalidOperationException($"Abgelehnt: {command} ({reason})")
{
    public MachineCommand Command { get; } = command;
    public string Reason { get; } = reason;
}
