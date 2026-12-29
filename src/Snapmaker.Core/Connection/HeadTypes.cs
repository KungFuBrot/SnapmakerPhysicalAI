using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Connection;

/// <summary>Kopfnummern (<c>headType</c>) der WLAN-Schnittstelle. USB meldet Namen und wird hierauf abgebildet.</summary>
public static class HeadTypes
{
    /// <summary>Anzeigename, wenn die Maschine keinen Kopf erkennt.</summary>
    public const string NoHead = "Kein Werkzeugkopf";

    public static Toolhead ToolheadOf(int headType) => headType switch
    {
        2 or 8 => Toolhead.Cnc,
        3 or 4 or 6 or 7 or 9 => Toolhead.Laser,
        _ => Toolhead.Printer3D,
    };

    public static string? ModelOf(int? headType) => headType switch
    {
        1 => "Druckkopf",
        2 => "Fräse",
        3 => "Laser 1,6 W",
        4 => "Laser 10 W",
        5 => "Dual-Extruder",
        6 => "Laser 20 W",
        7 => "Laser 40 W",
        8 => "Fräse 200 W",
        9 => "Laser 2 W",
        _ => null,
    };

    /// <summary>Kopfnummer aus der Antwort auf M1006; <c>null</c>, wenn der Kopf unbekannt ist.</summary>
    public static int? FromSerial(string name, IReadOnlyList<string> lines)
    {
        // Die 200-W-Fräse schreibt ihren Namen über das Logbuch der Firmware, nicht zwingend in dieselbe Zeile.
        if (lines.Any(l => l.Contains("200W CNC")))
            return 8;
        return name switch
        {
            // "3DP" steht für beide Druckköpfe; nur der Dual-Extruder nennt zusätzlich Werte je Düse.
            "3DP" => lines.Any(l => l.StartsWith("hotend_type") || l.Contains("Hotend offsets")) ? 5 : 1,
            "CNC" => 2,
            "LASER" => 3,
            "10W LASER" => 4,
            "20W LASER" => 6,
            "40W LASER" => 7,
            "2W RED LASER" => 9,
            _ => null,
        };
    }
}
