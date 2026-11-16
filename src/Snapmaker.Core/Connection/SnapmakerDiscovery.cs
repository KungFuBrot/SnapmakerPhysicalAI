using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Snapmaker.Core.Connection;

public sealed record DiscoveredMachine(string Name, string Address, string? Model, string? Status, string Raw);

/// <summary>
/// Sucht Snapmaker im lokalen Netz wie Luban: UDP-Broadcast "discover" an Port 20054.
/// Antwortformat: <c>Name@IP|model:…|status:…</c>.
/// </summary>
public static class SnapmakerDiscovery
{
    private const int Port = 20054;

    public static async Task<IReadOnlyList<DiscoveredMachine>> FindAsync(
        TimeSpan timeout, CancellationToken ct = default)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var payload = Encoding.ASCII.GetBytes("discover");

        foreach (var broadcast in BroadcastAddresses())
        {
            try
            {
                await udp.SendAsync(payload, new IPEndPoint(broadcast, Port), ct);
            }
            catch (SocketException)
            {
                // Schnittstelle ohne Broadcast (z. B. VPN): überspringen.
            }
        }

        var found = new Dictionary<string, DiscoveredMachine>();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var result = await udp.ReceiveAsync(timeoutCts.Token);
                var machine = Parse(Encoding.UTF8.GetString(result.Buffer), result.RemoteEndPoint.Address.ToString());
                found[machine.Address] = machine;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Suchzeit abgelaufen.
        }

        return found.Values.ToList();
    }

    /// <param name="senderAddress">Absender des Pakets; gilt als Adresse, falls die Antwort keine nennt.</param>
    public static DiscoveredMachine Parse(string reply, string senderAddress)
    {
        var parts = reply.Trim().Split('|');
        string name = parts[0], address = senderAddress;
        int at = parts[0].LastIndexOf('@');
        if (at >= 0)
        {
            name = parts[0][..at];
            if (IPAddress.TryParse(parts[0][(at + 1)..], out _))
                address = parts[0][(at + 1)..];
        }

        string? model = null, status = null;
        foreach (var part in parts.Skip(1))
        {
            int colon = part.IndexOf(':');
            if (colon < 0)
                continue;
            var value = part[(colon + 1)..].Trim();
            switch (part[..colon].Trim().ToLowerInvariant())
            {
                case "model": model = value; break;
                case "status": status = value; break;
            }
        }

        return new DiscoveredMachine(name, address, model, status, reply.Trim());
    }

    private static IEnumerable<IPAddress> BroadcastAddresses()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                var ip = unicast.Address.GetAddressBytes();
                var mask = unicast.IPv4Mask.GetAddressBytes();
                yield return new IPAddress(ip.Select((b, i) => (byte)(b | ~mask[i])).ToArray());
            }
        }
    }
}
