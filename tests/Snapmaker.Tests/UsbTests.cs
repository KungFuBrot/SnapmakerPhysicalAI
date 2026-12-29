using System.Globalization;
using Snapmaker.App;
using Snapmaker.Core.Connection;
using Snapmaker.Core.Machine;

namespace Snapmaker.Tests;

/// <summary>Nachgebaute serielle Gegenstelle mit den Antwortformaten der Firmware.</summary>
internal sealed class FakeSerial : ISerialLink
{
    private readonly Queue<string> _replies = new();
    private bool _relative;

    public double X { get; set; } = 10;
    public double Y { get; set; } = 20;
    public double Z { get; set; } = 100;
    /// <summary>Am A350T mit Dual-Extruder und beiden Kits gemessen (2026-12-28).</summary>
    public (double, double, double) Home { get; set; } = (-32, 308, 269.84);
    public string Homed { get; set; } = "YES";
    public string Head { get; set; } = "3DP";
    public bool Dual { get; set; }
    public bool Silent { get; set; }
    public bool Disposed { get; private set; }
    public List<string> Sent { get; } = [];

    public void DiscardInput()
    {
        lock (_replies) _replies.Clear();
    }

    public void WriteLine(string line)
    {
        lock (_replies)
        {
            Sent.Add(line);
            if (Silent)
                return;
            switch (line.Split(' ')[0])
            {
                case "M1005":
                    foreach (var info in new[] { "Marlin SM2-4.4.18", "kits:", " quick_change_kit", " reinforcement_kit", "Machine Size: L" })
                        _replies.Enqueue(info);
                    break;
                case "M1006":
                    _replies.Enqueue($"Tool Head: {Head}");
                    if (Dual)
                        _replies.Enqueue("hotend_type: 0: 1, 1: 1");
                    break;
                case "M1007": _replies.Enqueue($"Homed: {Homed}"); _replies.Enqueue("Origin offset X: 0.00"); break;
                case "M114":
                    _replies.Enqueue(string.Create(CultureInfo.InvariantCulture,
                        $"X:{X:0.00} Y:{Y:0.00} Z:{Z:0.00} E:0.00 Count X:0 Y:0 Z:0"));
                    break;
                case "M1010": _replies.Enqueue("Enclosure online: On"); _replies.Enqueue("Enclosure door: Closed"); break;
                case "G91": _relative = true; break;
                case "G90": _relative = false; break;
                case "G28": (X, Y, Z) = Home; break;
                case "G1":
                    var z = line.Split(' ').First(w => w[0] == 'Z')[1..];
                    Z = (_relative ? Z : 0) + double.Parse(z, CultureInfo.InvariantCulture);
                    break;
            }
            _replies.Enqueue("ok");
        }
    }

    public string ReadLine(TimeSpan timeout)
    {
        lock (_replies)
            return _replies.Count > 0 ? _replies.Dequeue() : throw new TimeoutException();
    }

    public void Dispose() => Disposed = true;
}

public class UsbTests
{
    private static MachineSession Session(FakeSerial serial) =>
        new(new HttpClient(), new TokenStore(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())))
        {
            OpenSerial = _ => serial,
            PollInterval = TimeSpan.FromMilliseconds(20),
        };

    /// <summary>Wartet, bis die Überwachung sperrt, höchstens 2 Sekunden.</summary>
    private static async Task<Snapshot> WaitForLockAsync(MachineSession session)
    {
        for (int i = 0; i < 100 && (await session.GetSnapshotAsync()).Armed; i++)
            await Task.Delay(20);
        return await session.GetSnapshotAsync();
    }

    [Fact]
    public async Task Freigabe_braucht_Bestaetigung_und_Schritt_wartet_auf_M400()
    {
        var serial = new FakeSerial();
        await using var session = Session(serial);
        Assert.True((await session.ConnectUsbAsync("COM9")).Ok);

        Assert.False((await session.JogAsync(0, 0, 1, 600)).Ok);
        Assert.False(session.SetArmed(true).Ok);
        Assert.True(session.SetArmed(true, noJobConfirmed: true).Ok);
        var result = await session.JogAsync(0, 0, 1, 600);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(101, serial.Z);
        lock (serial.Sent)
        {
            var moves = serial.Sent.Where(c => c.StartsWith('G') || c == "M400").ToList();
            Assert.Equal(["G91", "G1 X0 Y0 Z1 F600", "G90", "M400"], moves);
        }
    }

    [Theory]
    [InlineData(-32, 308, 269.84)] // gemessen: Dual-Extruder, Schnellwechsel- und Verstärkungs-Kit
    [InlineData(-19, 354, 334)] // laut Firmware: ein Extruder, ohne Kits
    public async Task Nach_Home_gilt_der_Arbeitsraum_ab_der_Home_Position(double x, double y, double z)
    {
        var serial = new FakeSerial { Home = (x, y, z) };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        session.SetArmed(true, noJobConfirmed: true);
        var home = await session.HomeAsync();
        Assert.True(home.Ok, home.Message);

        var down = await session.JogAsync(0, 0, -1, 600);
        Assert.True(down.Ok, down.Message);
        // Über die Endschalter hinaus bleibt gesperrt.
        Assert.False((await session.JogAsync(-1, 0, 0, 600)).Ok);
        Assert.False((await session.JogAsync(0, 1, 0, 600)).Ok);
        Assert.False((await session.JogAsync(0, 0, 2, 600)).Ok);
    }

    [Theory]
    [InlineData(-100, 347, 334)]
    [InlineData(0, 0, 330)]
    [InlineData(-32, 308, 345)]
    [InlineData(double.NaN, 308, 270)]
    public void Unglaubwuerdige_Home_Position_wird_nicht_uebernommen(double x, double y, double z) =>
        Assert.False(MachineProfile.SnapmakerA350T.IsPlausibleHome(new Position(x, y, z)));

    [Fact]
    public async Task Verbaute_Teile_werden_ausgelesen()
    {
        await using var session = Session(new FakeSerial { Dual = true });
        await session.ConnectUsbAsync("COM9");

        var snapshot = await session.GetSnapshotAsync();
        Assert.Equal("Dual-Extruder", snapshot.State!.ToolheadModel);
        Assert.True(snapshot.State.EnclosurePresent);
        Assert.Equal(["Schnellwechsel-Kit", "Verstärkungs-Kit"], snapshot.Kits);
    }

    [Fact]
    public async Task Kopfwechsel_sperrt_bis_zum_naechsten_Home()
    {
        var serial = new FakeSerial { Dual = true };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        session.SetArmed(true, noJobConfirmed: true);
        Assert.True((await session.HomeAsync()).Ok);

        (serial.Head, serial.Dual) = ("10W LASER", false);
        Assert.False((await WaitForLockAsync(session)).Armed);

        session.SetArmed(true, noJobConfirmed: true);
        var denied = await session.JogAsync(0, 0, -1, 600);
        Assert.False(denied.Ok);
        Assert.Contains("gewechselt", denied.Message);

        Assert.True((await session.HomeAsync()).Ok);
        var moved = await session.JogAsync(0, 0, -1, 600);
        Assert.True(moved.Ok, moved.Message);
    }

    [Fact]
    public async Task Fremde_Bewegung_sperrt()
    {
        var serial = new FakeSerial();
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        session.SetArmed(true, noJobConfirmed: true);

        serial.Z = 150;
        var snapshot = await WaitForLockAsync(session);
        Assert.False(snapshot.Armed);
        Assert.Contains(snapshot.Warnings, w => w.Contains("ohne Befehl"));
    }

    [Fact]
    public async Task Ohne_Antwort_keine_Verbindung_und_Port_wird_geschlossen()
    {
        var serial = new FakeSerial { Silent = true };
        await using var session = Session(serial);

        Assert.False((await session.ConnectUsbAsync("COM9")).Ok);
        Assert.True(serial.Disposed);
    }

    [Theory]
    [InlineData("NO", "3DP")]
    [InlineData("YES", "UNKNOWN")]
    [InlineData("YES", "NEUER KOPF")]
    public async Task Nicht_referenziert_oder_unbekannter_Kopf_bewegt_nichts(string homed, string head)
    {
        var serial = new FakeSerial { Homed = homed, Head = head };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        session.SetArmed(true, noJobConfirmed: true);

        Assert.False((await session.JogAsync(0, 0, 1, 600)).Ok);
        lock (serial.Sent)
            Assert.DoesNotContain(serial.Sent, c => c.StartsWith('G'));
    }

    [Fact]
    public async Task Ohne_Kopf_braucht_jede_Freigabe_die_Bestaetigung_und_ein_eigenes_Home()
    {
        var serial = new FakeSerial { Head = "UNKNOWN" };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");

        var refused = session.SetArmed(true, noJobConfirmed: true);
        Assert.False(refused.Ok);
        Assert.Contains("Kein Werkzeugkopf", refused.Message);
        Assert.False((await session.HomeAsync()).Ok);

        Assert.True(session.SetArmed(true, noJobConfirmed: true, noToolheadConfirmed: true).Ok);
        // Die Maschine meldet sich als referenziert, aber die App hat Home nicht selbst gefahren.
        var early = await session.JogAsync(0, 0, 1, 600);
        Assert.False(early.Ok);
        Assert.Contains("Home", early.Message);

        var home = await session.HomeAsync();
        Assert.True(home.Ok, home.Message);
        var moved = await session.JogAsync(0, 0, -1, 600);
        Assert.True(moved.Ok, moved.Message);

        session.Stop();
        Assert.False(session.SetArmed(true, noJobConfirmed: true).Ok);
    }

    [Fact]
    public async Task Ohne_Kopf_gilt_eine_hoehere_Z_Untergrenze_bis_sie_bewusst_gesenkt_wird()
    {
        var serial = new FakeSerial { Head = "UNKNOWN", Home = (-32, 308, 270) };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        Assert.Equal(MachineSession.DefaultNoToolheadMinZ, (await session.GetSnapshotAsync()).Limits.MinZ);
        session.SetArmed(true, noJobConfirmed: true, noToolheadConfirmed: true);
        Assert.True((await session.HomeAsync()).Ok);

        var denied = await session.GotoAsync(-32, 308, 99, 3000);
        Assert.False(denied.Ok);
        Assert.Contains("Z-Untergrenze", denied.Message);

        Assert.True(session.SetMinZ(60).Ok);
        // Mehrere Abfragen später gilt der bewusst gesetzte Wert noch.
        await Task.Delay(100);
        Assert.Equal(60, (await session.GetSnapshotAsync()).Limits.MinZ);
    }

    [Fact]
    public async Task Abgenommener_Kopf_sperrt_und_hebt_die_Z_Untergrenze_an()
    {
        var serial = new FakeSerial { Dual = true };
        await using var session = Session(serial);
        await session.ConnectUsbAsync("COM9");
        session.SetArmed(true, noJobConfirmed: true);
        Assert.True((await session.HomeAsync()).Ok);

        (serial.Head, serial.Dual) = ("UNKNOWN", false);
        var snapshot = await WaitForLockAsync(session);
        Assert.False(snapshot.Armed);
        Assert.Equal(MachineSession.DefaultNoToolheadMinZ, snapshot.Limits.MinZ);

        session.SetArmed(true, noJobConfirmed: true, noToolheadConfirmed: true);
        var denied = await session.JogAsync(0, 0, -1, 600);
        Assert.False(denied.Ok);
        Assert.Contains("gewechselt", denied.Message);
        Assert.True((await session.HomeAsync()).Ok);
        Assert.True((await session.JogAsync(0, 0, -1, 600)).Ok);

        // Taucht wieder ein Kopf auf, ist die Bestätigung hinfällig.
        (serial.Head, serial.Dual) = ("3DP", true);
        Assert.False((await WaitForLockAsync(session)).Armed);
    }

    [Theory]
    [InlineData("3DP", "", Toolhead.Printer3D, "Druckkopf")]
    [InlineData("UNKNOWN", "", Toolhead.None, HeadTypes.NoHead)]
    [InlineData("3DP", "echo:Hotend offsets: 0.00", Toolhead.Printer3D, "Dual-Extruder")]
    [InlineData("LASER", "", Toolhead.Laser, "Laser 1,6 W")]
    [InlineData("10W LASER", "", Toolhead.Laser, "Laser 10 W")]
    [InlineData("CNC", "", Toolhead.Cnc, "Fräse")]
    [InlineData("", "200W CNC", Toolhead.Cnc, "Fräse 200 W")]
    public void Kopf_wird_erkannt(string head, string extra, Toolhead toolhead, string model)
    {
        var state = SnapmakerSerialConnection.ParseState(
            [$"Tool Head: {head}", extra, "Homed: YES", "X:1.00 Y:2.00 Z:3.00 E:0.00"]);

        Assert.Equal((toolhead, model, MachineActivity.Idle), (state.Toolhead, state.ToolheadModel, state.Activity));
    }

    [Theory]
    [InlineData("Enclosure online: Off")]
    [InlineData("Enclosure door: Open")]
    [InlineData("")]
    public void Ohne_eindeutig_geschlossene_Tuer_gilt_sie_als_offen(string enclosure)
    {
        var state = SnapmakerSerialConnection.ParseState(
            ["Tool Head: 10W LASER", "Homed: YES", "X:1.00 Y:2.00 Z:3.00 E:0.00", enclosure]);

        Assert.Equal(Toolhead.Laser, state.Toolhead);
        Assert.False(state.EnclosureClosed);
    }
}
