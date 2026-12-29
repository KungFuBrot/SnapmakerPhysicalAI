namespace Snapmaker.Core.Machine;

/// <summary>Position im Maschinenkoordinatensystem, alle Werte in Millimetern.</summary>
public readonly record struct Position(double X, double Y, double Z)
{
    public static Position Origin { get; } = new(0, 0, 0);

    public double DistanceTo(Position other)
    {
        double dx = other.X - X, dy = other.Y - Y, dz = other.Z - Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public override string ToString() => $"X{X:0.###} Y{Y:0.###} Z{Z:0.###}";
}

/// <summary>Nennmaße des Arbeitsraums.</summary>
public sealed record WorkVolume(double X, double Y, double Z);

/// <summary>Erlaubter Bereich in Maschinenkoordinaten, Grenzen eingeschlossen.</summary>
public readonly record struct WorkBounds(Position Min, Position Max)
{
    public bool Contains(Position p) =>
        p.X >= Min.X && p.X <= Max.X &&
        p.Y >= Min.Y && p.Y <= Max.Y &&
        p.Z >= Min.Z && p.Z <= Max.Z;

    public override string ToString() => $"{Min} bis {Max}";
}
