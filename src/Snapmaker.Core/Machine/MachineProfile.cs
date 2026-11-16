namespace Snapmaker.Core.Machine;

public enum Toolhead
{
    Printer3D,
    Laser,
    Cnc,
}

/// <summary>Was die Maschine gerade tut. Bewegt wird nur im Leerlauf.</summary>
public enum MachineActivity
{
    Idle,
    Running,
    Paused,
    Unknown,
}

/// <summary>
/// Physische Grenzen einer Maschine. Die Sicherheitsschicht prüft jeden Befehl gegen dieses Profil.
/// </summary>
public sealed record MachineProfile(
    string Name,
    IReadOnlyDictionary<Toolhead, WorkVolume> WorkVolumes,
    double MaxFeedrateMmPerMin,
    double MaxLaserPowerPercent)
{
    /// <summary>Größte Strecke je Achse für einen einzelnen Schritt (<see cref="Jog"/>).</summary>
    public double MaxJogStepMm { get; init; } = 50;

    /// <summary>
    /// Z-Untergrenze. Abwärtsbewegungen unter diese Höhe werden abgelehnt; sie schützt Bett und Werkzeug,
    /// solange die Werkzeuglänge nicht eingemessen ist.
    /// </summary>
    public double MinZMm { get; init; }

    /// <summary>Position nach der Referenzfahrt. Am echten Gerät nachmessen (docs/phase-1.md, Paket 1.7).</summary>
    public Position HomePosition { get; init; } = Position.Origin;

    /// <summary>
    /// Snapmaker 2.0 A350T. Arbeitsräume laut Herstellerangaben; vor dem ersten echten Lauf
    /// an der eigenen Maschine nachmessen. Die Leistungsgrenze für den Laser ist bewusst
    /// konservativ und wird erst nach Tests angehoben.
    /// </summary>
    public static MachineProfile SnapmakerA350T { get; } = new(
        Name: "Snapmaker 2.0 A350T",
        WorkVolumes: new Dictionary<Toolhead, WorkVolume>
        {
            [Toolhead.Printer3D] = new(320, 350, 330),
            [Toolhead.Laser] = new(320, 350, 330),
            [Toolhead.Cnc] = new(320, 350, 275),
        },
        MaxFeedrateMmPerMin: 6000,
        MaxLaserPowerPercent: 30)
    {
        HomePosition = new Position(0, 0, 330),
    };

    public WorkVolume VolumeFor(Toolhead toolhead) => WorkVolumes[toolhead];
}

/// <summary>Zustand der Maschine, wie ihn die Verbindung meldet.</summary>
public sealed record MachineState(
    Toolhead Toolhead,
    bool IsHomed,
    Position Position,
    double LaserPowerPercent,
    bool EnclosureClosed)
{
    public MachineActivity Activity { get; init; } = MachineActivity.Idle;

    /// <summary>Verschiebung des Arbeitsnullpunkts, wie die Maschine sie meldet.</summary>
    public Position OriginOffset { get; init; } = Position.Origin;

    public bool LaserActive => LaserPowerPercent > 0;
}
