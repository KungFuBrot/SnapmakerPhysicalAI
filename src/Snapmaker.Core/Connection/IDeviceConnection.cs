using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Connection;

/// <summary>Verbindung zu einem echten Gerät (WLAN oder USB).</summary>
public interface IDeviceConnection : IMachineConnection
{
    string? Series { get; }

    int? HeadType { get; }

    string? LastRawStatus { get; }

    /// <summary>Gemeldete Umbau-Kits. <c>null</c>, wenn die Verbindung sie nicht abfragen kann.</summary>
    IReadOnlyList<string>? Kits { get; }

    /// <summary>Zustand, oder <c>null</c>, solange die Maschine noch nicht bereit ist.</summary>
    Task<MachineState?> TryGetStateAsync(CancellationToken ct = default);

    Task DisconnectAsync(CancellationToken ct = default);
}
