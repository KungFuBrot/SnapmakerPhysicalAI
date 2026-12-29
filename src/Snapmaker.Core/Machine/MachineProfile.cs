namespace Snapmaker.Core.Machine;

public enum Toolhead
{
    Printer3D,
    Laser,
    Cnc,

    /// <summary>Die Maschine meldet keinen Kopf, z. B. mit dem gedruckten Stifthalter.</summary>
    None,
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
            [Toolhead.None] = new(320, 350, 330),
        },
        MaxFeedrateMmPerMin: 3000,
        MaxLaserPowerPercent: 30)
    {
        HomePosition = new Position(0, 0, 330),
    };

    /// <summary>
    /// Am echten Gerät nach der Referenzfahrt ausgelesene Position. Sie liegt an den Endschaltern:
    /// X am unteren, Y und Z am oberen Ende (Firmware des A350).
    /// </summary>
    public Position? HomeReference { get; init; }

    /// <summary>
    /// Kopf, der beim Verbinden oder bei der letzten Referenzfahrt montiert war. Jeder Kopf hat einen eigenen
    /// Versatz: Meldet die Maschine einen anderen, ist erst wieder eine Referenzfahrt nötig.
    /// </summary>
    public string? HomedToolheadModel { get; init; }

    /// <summary>
    /// Ein Mensch hat bestätigt, dass wirklich kein Werkzeugkopf montiert ist. Nur dann wird ohne gemeldeten Kopf
    /// gefahren, denn ein montierter Kopf mit losem Kabel meldet sich genauso.
    /// </summary>
    public bool NoToolheadConfirmed { get; init; }

    public WorkVolume VolumeFor(Toolhead toolhead) => WorkVolumes[toolhead];

    /// <summary>
    /// Erlaubter Bereich. Ohne Bezugspunkt von 0 bis zum Nennmaß. Mit Bezugspunkt reicht jede Achse vom
    /// Endschalter höchstens um das Nennmaß in die Maschine, und Y und Z nie unter 0.
    /// </summary>
    public WorkBounds BoundsFor(Toolhead toolhead)
    {
        var v = VolumeFor(toolhead);
        if (HomeReference is not { } h)
            return new WorkBounds(Position.Origin, new Position(v.X, v.Y, v.Z));
        return new WorkBounds(
            new Position(h.X, Math.Max(0, h.Y - v.Y), Math.Max(0, h.Z - v.Z)),
            new Position(Math.Min(v.X, h.X + v.X), h.Y, h.Z));
    }

    /// <summary>
    /// Passt die Position zu den Endschaltern? Alles andere wird nicht als Bezugspunkt übernommen.
    /// Y und Z dürfen deutlich unter dem Nennmaß liegen: Dual-Extruder, Schnellwechsel- und Verstärkungs-Kit
    /// verkürzen den Weg, und der Arbeitsraum wird dadurch nur kleiner. Nach oben ist die Grenze eng, denn
    /// eine zu hoch gemeldete Position hieße, dass das Werkzeug tiefer steht als angenommen.
    /// </summary>
    public bool IsPlausibleHome(Position h)
    {
        var v = VolumeFor(Toolhead.Printer3D);
        return h.X >= -40 && h.X <= 10
            && h.Y >= v.Y - 100 && h.Y <= v.Y + 10
            && h.Z >= v.Z - 100 && h.Z <= v.Z + 10;
    }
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

    /// <summary>Genaues Modell des Kopfes, z. B. "Dual-Extruder". <c>null</c>, wenn nicht gemeldet.</summary>
    public string? ToolheadModel { get; init; }

    /// <summary>Ist ein Gehäuse angeschlossen? <c>null</c>, wenn nicht gemeldet.</summary>
    public bool? EnclosurePresent { get; init; }
}
