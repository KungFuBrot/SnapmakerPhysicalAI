using Snapmaker.App;
using Snapmaker.Core.Connection;
using Snapmaker.Core.Machine;
using Snapmaker.Core.Safety;

namespace Snapmaker.Tests;

public class JogRuleTests
{
    private static readonly MachineProfile Profile = MachineProfile.SnapmakerA350T with { MinZMm = 20 };
    private static readonly SafetyGuard Guard = new(Profile);

    private static MachineState At(double x, double y, double z) =>
        new(Toolhead.Printer3D, IsHomed: true, new Position(x, y, z), 0, EnclosureClosed: true);

    [Fact]
    public void Jog_inside_work_volume_is_allowed()
    {
        Assert.True(Guard.Evaluate(At(100, 100, 100), new Jog(10, -10, 5, 1500)).Allowed);
    }

    [Fact]
    public void Jog_before_homing_is_denied()
    {
        var state = At(100, 100, 100) with { IsHomed = false };
        Assert.False(Guard.Evaluate(state, new Jog(1, 0, 0, 1500)).Allowed);
    }

    [Theory]
    [InlineData(51, 0, 0)]
    [InlineData(0, -51, 0)]
    [InlineData(0, 0, 50.5)]
    public void Jog_longer_than_max_step_is_denied(double dx, double dy, double dz)
    {
        Assert.False(Guard.Evaluate(At(150, 150, 150), new Jog(dx, dy, dz, 1500)).Allowed);
    }

    [Theory]
    [InlineData(315, 100, 10, 0, 0)]   // über X max
    [InlineData(5, 100, -10, 0, 0)]    // unter X min
    [InlineData(100, 345, 0, 10, 0)]   // über Y max
    [InlineData(100, 100, 0, 0, 0)]    // Länge 0
    public void Jog_leaving_work_volume_or_empty_is_denied(double x, double y, double dx, double dy, double dz)
    {
        Assert.False(Guard.Evaluate(At(x, y, 100), new Jog(dx, dy, dz, 1500)).Allowed);
    }

    [Fact]
    public void Jog_exactly_to_the_limit_is_allowed()
    {
        Assert.True(Guard.Evaluate(At(310, 100, 100), new Jog(10, 0, 0, 1500)).Allowed);
    }

    [Fact]
    public void Jog_below_z_floor_is_denied_but_leaving_it_upwards_is_allowed()
    {
        Assert.False(Guard.Evaluate(At(100, 100, 25), new Jog(0, 0, -10, 1500)).Allowed);
        Assert.True(Guard.Evaluate(At(100, 100, 25), new Jog(0, 0, -5, 1500)).Allowed);
        // Steht die Maschine schon unter der Grenze, darf sie nach oben und seitlich, aber nicht tiefer.
        Assert.True(Guard.Evaluate(At(100, 100, 5), new Jog(0, 0, 5, 1500)).Allowed);
        Assert.True(Guard.Evaluate(At(100, 100, 5), new Jog(5, 0, 0, 1500)).Allowed);
        Assert.False(Guard.Evaluate(At(100, 100, 5), new Jog(0, 0, -1, 1500)).Allowed);
    }

    [Theory]
    [InlineData(MachineActivity.Running)]
    [InlineData(MachineActivity.Paused)]
    [InlineData(MachineActivity.Unknown)]
    public void Nothing_moves_unless_machine_is_idle(MachineActivity activity)
    {
        var state = At(100, 100, 100) with { Activity = activity };
        Assert.False(Guard.Evaluate(state, new Jog(1, 0, 0, 1500)).Allowed);
        Assert.False(Guard.Evaluate(state, new MoveTo(new(50, 50, 50), 1500)).Allowed);
        Assert.False(Guard.Evaluate(state, new Home()).Allowed);
    }

    [Fact]
    public void Jog_gcode_is_relative_and_returns_to_absolute()
    {
        Assert.Equal("G91\nG1 X0.1 Y0 Z-2.5 F1500\nG90", new Jog(0.1, 0, -2.5, 1500).ToGCode());
    }
}

public class EmulatedMachineTests
{
    [Fact]
    public async Task Home_then_jog_ends_at_expected_position()
    {
        var emulator = new EmulatedMachine(MachineProfile.SnapmakerA350T, speedFactor: 1000);
        await emulator.ExecuteAsync(new Home());
        await emulator.ExecuteAsync(new Jog(10, 20, -30, 3000));

        var state = await emulator.GetStateAsync();
        Assert.True(state.IsHomed);
        Assert.Equal(new Position(10, 20, 300), state.Position);
    }

    [Fact]
    public async Task Position_moves_gradually_and_freezes_when_cancelled()
    {
        var emulator = new EmulatedMachine(MachineProfile.SnapmakerA350T);
        var start = (await emulator.GetStateAsync()).Position;
        using var cts = new CancellationTokenSource();

        var move = emulator.ExecuteAsync(new Jog(50, 0, 0, 600), cts.Token); // 5 Sekunden Fahrzeit
        await Task.Delay(300);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);

        var stopped = (await emulator.GetStateAsync()).Position;
        Assert.InRange(stopped.X, start.X + 0.5, start.X + 25);
        await Task.Delay(100);
        Assert.Equal(stopped, (await emulator.GetStateAsync()).Position);
    }
}

public class SnapmakerHttpConnectionTests
{
    [Fact]
    public async Task Connect_waits_for_touchscreen_then_reads_state()
    {
        var fake = new FakeSnapmaker { PendingConfirmations = 2, Homed = true };
        var connection = new SnapmakerHttpConnection(fake.CreateClient(), "192.168.1.50");

        await connection.ConnectAsync();
        Assert.Equal(FakeSnapmaker.IssuedToken, connection.Token);
        Assert.Null(await connection.TryGetStateAsync());
        Assert.Null(await connection.TryGetStateAsync());

        var state = await connection.GetStateAsync();
        Assert.Equal(new Position(10, 20, 100), state.Position);
        Assert.True(state.IsHomed);
        Assert.Equal(MachineActivity.Idle, state.Activity);
        Assert.Equal(Toolhead.Printer3D, state.Toolhead);
        Assert.StartsWith("POST 192.168.1.50:8080/api/v1/connect", fake.Requests[0]);
    }

    [Fact]
    public async Task Jog_is_sent_line_by_line_with_token()
    {
        var fake = new FakeSnapmaker { Homed = true };
        var connection = new SnapmakerHttpConnection(fake.CreateClient(), "192.168.1.50");
        await connection.ConnectAsync();

        await connection.ExecuteAsync(new Jog(1.5, 0, -2, 1200));

        Assert.Equal(["G91", "G1 X1.5 Y0 Z-2 F1200", "G90"], fake.ReceivedCode);
        Assert.Equal(new Position(11.5, 20, 98), (await connection.GetStateAsync()).Position);
    }

    [Fact]
    public void Status_with_missing_fields_is_read_conservatively()
    {
        var state = SnapmakerHttpConnection.ParseStatus("""{"status":"WHATEVER"}""", Toolhead.Laser);

        Assert.Equal(MachineActivity.Unknown, state.Activity);
        Assert.False(state.IsHomed);
        Assert.False(state.EnclosureClosed);
        Assert.True(double.IsNaN(state.Position.X));
        // Ohne gültige Position lehnt die Sicherheitsschicht jede Bewegung ab.
        var guard = new SafetyGuard(MachineProfile.SnapmakerA350T);
        var homedIdle = state with { IsHomed = true, Activity = MachineActivity.Idle };
        Assert.False(guard.Evaluate(homedIdle, new Jog(1, 0, 0, 1000)).Allowed);
    }

    [Fact]
    public void Discovery_reply_is_parsed()
    {
        var machine = SnapmakerDiscovery.Parse("Mein Snapmaker@192.168.1.50|model:Snapmaker 2 Model A350|status:IDLE", "10.0.0.1");

        Assert.Equal("Mein Snapmaker", machine.Name);
        Assert.Equal("192.168.1.50", machine.Address);
        Assert.Equal("Snapmaker 2 Model A350", machine.Model);
        Assert.Equal("IDLE", machine.Status);
        Assert.Equal("10.0.0.1", SnapmakerDiscovery.Parse("irgendwas", "10.0.0.1").Address);
    }
}

public class MachineSessionTests : IDisposable
{
    private readonly string _tokenFile = Path.Combine(Path.GetTempPath(), $"snapmaker-test-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_tokenFile);

    private async Task<(MachineSession Session, FakeSnapmaker Fake)> ConnectedAsync(FakeSnapmaker fake)
    {
        var session = new MachineSession(fake.CreateClient(), new TokenStore(_tokenFile))
        {
            PollInterval = TimeSpan.FromMilliseconds(20),
            MoveGrace = TimeSpan.FromMilliseconds(300),
        };
        Assert.True((await session.ConnectSnapmakerAsync("192.168.1.50")).Ok);
        for (int i = 0; i < 100 && (await session.GetSnapshotAsync()).Link != "connected"; i++)
            await Task.Delay(20);
        Assert.Equal("connected", (await session.GetSnapshotAsync()).Link);
        return (session, fake);
    }

    [Fact]
    public async Task Real_machine_is_locked_until_armed()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true, PendingConfirmations = 2 });
        await using var _ = session;

        var snapshot = await session.GetSnapshotAsync();
        Assert.False(snapshot.Armed);
        Assert.Equal(MachineSession.DefaultRealMinZ, snapshot.Limits.MinZ);

        Assert.False((await session.JogAsync(1, 0, 0, 1500)).Ok);
        Assert.False((await session.HomeAsync()).Ok);
        Assert.Empty(fake.ReceivedCode);
    }

    [Fact]
    public async Task Armed_jog_moves_the_machine_and_token_is_remembered()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true });
        await using var _ = session;
        session.SetArmed(true);

        var result = await session.JogAsync(0, 0, 1, 1500);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(101, fake.Z);
        Assert.Equal(FakeSnapmaker.IssuedToken, new TokenStore(_tokenFile).Get("192.168.1.50"));
    }

    [Fact]
    public async Task Denied_jog_never_reaches_the_machine()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true, Z = 22 });
        await using var _ = session;
        session.SetArmed(true);

        Assert.False((await session.JogAsync(0, 0, -5, 1500)).Ok);   // unter Z-Untergrenze 20
        Assert.False((await session.JogAsync(60, 0, 0, 1500)).Ok);   // Schritt zu groß
        fake.Status = "RUNNING";
        await Task.Delay(60);
        Assert.False((await session.JogAsync(1, 0, 0, 1500)).Ok);    // Maschine arbeitet
        Assert.Empty(fake.ReceivedCode);
    }

    [Fact]
    public async Task Position_mismatch_locks_movement()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true, IgnoreMoves = true });
        await using var _ = session;
        session.SetArmed(true);

        var result = await session.JogAsync(1, 0, 0, 1500);

        Assert.False(result.Ok);
        Assert.Contains("Soll/Ist", result.Message);
        var snapshot = await session.GetSnapshotAsync();
        Assert.False(snapshot.Armed);
        Assert.Contains(snapshot.Warnings, w => w.Contains("Soll/Ist"));
    }

    [Theory]
    [InlineData("""{"status":"IDLE",""")]
    [InlineData("[]")]
    [InlineData("<html>Busy</html>")]
    public async Task Garbled_status_does_not_end_the_monitoring(string garbled)
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true });
        await using var _ = session;
        session.SetArmed(true);

        // Hält der Ausfall an, gilt die Verbindung als verloren und die Bewegung ist gesperrt.
        fake.GarbledStatus = garbled;
        var snapshot = await WaitForLinkAsync(session, "lost");
        Assert.False(snapshot.Armed);
        Assert.Contains(snapshot.Warnings, w => w.Contains("verloren"));

        // Danach wird weiter abgefragt: Die App findet von selbst zurück, gibt aber nicht von selbst frei.
        fake.GarbledStatus = null;
        fake.X = 77;
        snapshot = await WaitForLinkAsync(session, "connected");
        Assert.Equal(77, snapshot.State!.X);
        Assert.False(snapshot.Armed);
    }

    [Fact]
    public async Task Garbled_status_during_a_command_locks_movement()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true });
        await using var _ = session;
        session.PollInterval = TimeSpan.FromMinutes(1); // nur der Fahrbefehl selbst soll fragen
        await Task.Delay(60);
        session.SetArmed(true);

        fake.GarbledStatus = "[]";
        var result = await session.JogAsync(0, 0, 1, 1500);

        Assert.False(result.Ok);
        Assert.False((await session.GetSnapshotAsync()).Armed);
        Assert.Empty(fake.ReceivedCode);
    }

    private static async Task<Snapshot> WaitForLinkAsync(MachineSession session, string link)
    {
        for (int i = 0; i < 100 && (await session.GetSnapshotAsync()).Link != link; i++)
            await Task.Delay(20);
        var snapshot = await session.GetSnapshotAsync();
        Assert.Equal(link, snapshot.Link);
        return snapshot;
    }

    [Fact]
    public async Task Goto_travels_in_steps_and_refuses_unreachable_targets()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true });
        await using var _ = session;
        session.SetArmed(true);

        Assert.False((await session.GotoAsync(400, 20, 100, 3000)).Ok);
        Assert.Empty(fake.ReceivedCode);

        var result = await session.GotoAsync(130, 20, 100, 3000);
        Assert.True(result.Ok, result.Message);
        Assert.Equal(130, fake.X, 3);
        Assert.Equal(3, fake.ReceivedCode.Count(c => c.StartsWith("G1"))); // 120 mm in Stücken von höchstens 50 mm
    }

    [Fact]
    public async Task Stop_locks_and_emulator_halts_mid_move()
    {
        await using var session = new MachineSession(new FakeSnapmaker().CreateClient(), new TokenStore(_tokenFile));
        await session.ConnectEmulatorAsync();
        Assert.True((await session.GetSnapshotAsync()).Armed);
        Assert.False((await session.JogAsync(1, 0, 0, 1500)).Ok); // noch nicht referenziert

        var homing = session.HomeAsync();
        await Task.Delay(200);
        session.Stop();
        var result = await homing;

        Assert.False(result.Ok);
        var snapshot = await session.GetSnapshotAsync();
        Assert.False(snapshot.Armed);
        Assert.False(snapshot.State!.Homed);
        Assert.False((await session.JogAsync(1, 0, 0, 1500)).Ok);
    }

    /// <summary>Emulation im Zeitraffer, referenziert, mit einer laufenden Fahrt über 300 mm nach dem ersten Teilstück.</summary>
    private async Task<(MachineSession Session, Task<CommandResult> Travel)> TravellingEmulatorAsync()
    {
        var session = new MachineSession(new FakeSnapmaker().CreateClient(), new TokenStore(_tokenFile)) { EmulatorSpeed = 5 };
        await session.ConnectEmulatorAsync();
        var home = await session.HomeAsync();
        Assert.True(home.Ok, home.Message);

        var travel = session.GotoAsync(300, 100, 200, 3000);
        for (int i = 0; i < 500 && await StepsAsync(session) == 0; i++)
            await Task.Delay(10);
        Assert.Equal(1, await StepsAsync(session));
        return (session, travel);
    }

    private static async Task<int> StepsAsync(MachineSession session) =>
        (await session.GetSnapshotAsync()).Log.Count(l => l.Text.StartsWith("Schritt"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // gleich wieder freigegeben: Die alte Fahrt darf trotzdem nicht weiterlaufen.
    public async Task Withdrawn_approval_ends_a_running_goto(bool rearmAtOnce)
    {
        var (session, travel) = await TravellingEmulatorAsync();
        await using var _ = session;

        Assert.True(session.SetArmed(false).Ok);
        if (rearmAtOnce)
            Assert.True(session.SetArmed(true).Ok);
        var result = await travel;

        Assert.False(result.Ok, result.Message);
        // Höchstens das Teilstück, das beim Entzug schon lief, wird noch fertig.
        Assert.InRange(await StepsAsync(session), 1, 2);
        var halted = (await session.GetSnapshotAsync()).State!;
        await Task.Delay(300);
        Assert.Equal(halted, (await session.GetSnapshotAsync()).State);

        Assert.Equal(rearmAtOnce, (await session.GetSnapshotAsync()).Armed);
        if (!rearmAtOnce)
            Assert.False((await session.GotoAsync(300, 100, 200, 3000)).Ok);

        // Eine neue Freigabe wirkt wieder normal.
        Assert.True(session.SetArmed(true).Ok);
        var again = await session.GotoAsync(300, 100, 200, 3000);
        Assert.True(again.Ok, again.Message);
        Assert.Equal(300, (await session.GetSnapshotAsync()).State!.X!.Value, 1);
    }

    [Fact]
    public async Task Lost_connection_ends_a_running_goto_even_if_the_machine_comes_back()
    {
        var (session, fake) = await ConnectedAsync(new FakeSnapmaker { Homed = true });
        await using var _ = session;
        session.SetArmed(true);
        var held = new TaskCompletionSource();
        fake.MovesHeldUntil = held.Task;

        // Der Fahrbefehl wartet auf seine Antwort, nur die Überwachung bemerkt den Ausfall.
        var travel = session.GotoAsync(300, 20, 100, 3000);
        for (int i = 0; i < 100 && MovesSent() == 0; i++)
            await Task.Delay(10);
        fake.GarbledStatus = "[]";
        await WaitForLinkAsync(session, "lost");
        fake.GarbledStatus = null;
        await WaitForLinkAsync(session, "connected");
        held.SetResult();
        var result = await travel;

        Assert.False(result.Ok, result.Message);
        Assert.False((await session.GetSnapshotAsync()).Armed);
        Assert.Equal(1, MovesSent());

        Assert.True(session.SetArmed(true).Ok);
        var again = await session.GotoAsync(100, 20, 100, 3000);
        Assert.True(again.Ok, again.Message);

        int MovesSent()
        {
            lock (fake.Requests)
                return fake.ReceivedCode.Count(c => c.StartsWith("G1"));
        }
    }
}
