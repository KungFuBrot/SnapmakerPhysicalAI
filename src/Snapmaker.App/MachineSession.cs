using System.Text.Json;
using Snapmaker.Core.Connection;
using Snapmaker.Core.Machine;
using Snapmaker.Core.Safety;

namespace Snapmaker.App;

public sealed record CommandResult(bool Ok, string Message);

public sealed record LogEntry(DateTimeOffset Time, string Level, string Text);

public sealed record StateDto(
    double? X, double? Y, double? Z, bool Homed, string Toolhead, string Activity,
    double OffsetX, double OffsetY, double OffsetZ, bool EnclosureClosed,
    string? ToolheadModel, bool? EnclosurePresent);

public sealed record LimitsDto(
    double MinX, double MinY, double X, double Y, double Z, double MinZ, double MaxStep, double MaxFeedrate,
    double HomeX, double HomeY, double HomeZ);

public sealed record Snapshot(
    string Mode, string Link, string? Host, string? Series, int? HeadType,
    bool Armed, bool Busy, StateDto? State, LimitsDto Limits,
    IReadOnlyList<string> Warnings, IReadOnlyList<LogEntry> Log, string? RawStatus,
    IReadOnlyList<string>? Kits);

/// <summary>Merkt sich Tokens je Gerät außerhalb des Repositorys.</summary>
public sealed class TokenStore(string path)
{
    public static TokenStore Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SnapmakerPhysicalAI", "tokens.json"));

    public string? Get(string host) => Load().GetValueOrDefault(host);

    public void Set(string host, string token)
    {
        var all = Load();
        all[host] = token;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(all));
    }

    private Dictionary<string, string> Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return [];
        }
    }
}

/// <summary>
/// Die eine Verbindung der App zur Maschine (Emulation oder echtes Gerät) samt Freigabe, Stopp und Protokoll.
/// Jeder Fahrbefehl geht über <see cref="SafeMachine"/>; diese Klasse ergänzt die Regeln,
/// die Zeit und Ablauf betreffen (ein Befehl nach dem anderen, Soll/Ist-Kontrolle).
/// </summary>
public sealed class MachineSession(HttpClient http, TokenStore tokens) : IAsyncDisposable
{
    /// <summary>Z-Untergrenze am echten Gerät, bis das Werkzeug eingemessen ist.</summary>
    public const double DefaultRealMinZ = 20;

    /// <summary>
    /// Z-Untergrenze ohne Werkzeugkopf. Wie weit der Stift nach unten ragt, weiß die App nicht;
    /// Z 0 bezieht sich auf die Länge eines echten Kopfes.
    /// </summary>
    public const double DefaultNoToolheadMinZ = 100;

    private const double PositionTolerance = 0.1;
    private const int MaxLogEntries = 200;

    private readonly object _lock = new();
    private readonly List<LogEntry> _log = [];

    private MachineProfile _profile = MachineProfile.SnapmakerA350T;
    private IMachineConnection? _connection;
    private IDeviceConnection? _real;
    private SafeMachine? _machine;
    private SafetyGuard _guard = new(MachineProfile.SnapmakerA350T);
    private string _mode = "none";
    private string _link = "disconnected";
    private string? _host;
    private bool _armed;
    private int _busy;
    private string? _alert;
    private MachineState? _lastRealState;
    private CancellationTokenSource _stop = new();
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;

    /// <summary>Abstand der Zustandsabfragen am echten Gerät. Tests verkürzen ihn.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Zusätzliche Wartezeit über die rechnerische Fahrzeit hinaus.</summary>
    public TimeSpan MoveGrace { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Zeitraffer der Emulation. Tests erhöhen ihn.</summary>
    public double EmulatorSpeed { get; set; } = 1;

    /// <summary>Öffnet den seriellen Anschluss. Tests setzen eine nachgebaute Gegenstelle ein.</summary>
    public Func<string, ISerialLink> OpenSerial { get; set; } = port => new SerialPortLink(port);

    public async Task ConnectEmulatorAsync()
    {
        await DisconnectAsync();
        lock (_lock)
        {
            _profile = _profile with { MinZMm = 0 };
            var emulator = new EmulatedMachine(_profile, speedFactor: EmulatorSpeed);
            Attach(emulator, "emulator", host: null);
            _link = "connected";
            _armed = true;
        }
        Log("info", "Emulation verbunden. Bewegung ist frei.");
    }

    public async Task<CommandResult> ConnectSnapmakerAsync(string host, CancellationToken ct = default)
    {
        host = host.Trim();
        if (host.Length == 0)
            return new(false, "Keine Adresse angegeben.");

        await DisconnectAsync();
        SnapmakerHttpConnection real;
        try
        {
            real = new SnapmakerHttpConnection(http, host, tokens.Get(host));
            await real.ConnectAsync(ct);
        }
        catch (Exception ex) when (ex is MachineConnectionException or UriFormatException)
        {
            Log("error", $"Verbindung zu {host} fehlgeschlagen: {ex.Message}");
            return new(false, ex.Message);
        }

        lock (_lock)
        {
            AttachDevice(real, "snapmaker", host);
            _link = "waiting";
        }
        Log("info", $"Mit {host} angemeldet. Bitte am Touchscreen bestätigen. Bewegung bleibt gesperrt.");
        return new(true, "Angemeldet. Bitte am Touchscreen bestätigen.");
    }

    public async Task<CommandResult> ConnectUsbAsync(string port, CancellationToken ct = default)
    {
        port = port.Trim();
        if (port.Length == 0)
            return new(false, "Kein COM-Port angegeben.");

        await DisconnectAsync();
        SnapmakerSerialConnection? real = null;
        try
        {
            real = new SnapmakerSerialConnection(OpenSerial(port));
            // Erst als verbunden gelten, wenn die Maschine verständlich antwortet.
            var state = await real.GetStateAsync(ct);
            lock (_lock)
            {
                AttachDevice(real, "usb", port);
                TrackState(state);
                _link = "connected";
            }
        }
        catch (Exception ex)
        {
            if (real is not null)
                await real.DisconnectAsync(CancellationToken.None);
            Log("error", $"Verbindung über {port} fehlgeschlagen: {ex.Message}");
            return new(false, ex.Message);
        }
        Log("info", $"Über {port} verbunden. Bewegung ist gesperrt, bis sie freigegeben wird.");
        return new(true, "Verbunden.");
    }

    public async Task DisconnectAsync()
    {
        Stop(log: false);

        IDeviceConnection? real;
        CancellationTokenSource? pollCts;
        Task? pollTask;
        lock (_lock)
        {
            real = _real;
            pollCts = _pollCts;
            pollTask = _pollTask;
            bool wasConnected = _connection is not null;
            _real = null;
            _pollCts = null;
            _pollTask = null;
            _connection = null;
            _machine = null;
            _lastRealState = null;
            _mode = "none";
            _link = "disconnected";
            _host = null;
            Disarm();
            _alert = null;
            _profile = _profile with { HomeReference = null, HomedToolheadModel = null, NoToolheadConfirmed = false };
            if (!wasConnected)
                return;
        }

        pollCts?.Cancel();
        if (pollTask is not null)
            await pollTask.ContinueWith(_ => { }, TaskScheduler.Default);
        pollCts?.Dispose();

        if (real is not null)
        {
            try
            {
                await real.DisconnectAsync();
            }
            catch (MachineConnectionException)
            {
                // Gerät schon weg: Trennen ist trotzdem erledigt.
            }
        }
        Log("info", "Getrennt.");
    }

    /// <param name="noJobConfirmed">
    /// Nur bei USB nötig: Der Mensch bestätigt, dass am Touchscreen kein Auftrag läuft.
    /// </param>
    /// <param name="noToolheadConfirmed">
    /// Nur nötig, wenn die Maschine keinen Kopf meldet: Der Mensch bestätigt, dass wirklich keiner montiert ist.
    /// </param>
    public CommandResult SetArmed(bool armed, bool noJobConfirmed = false, bool noToolheadConfirmed = false)
    {
        lock (_lock)
        {
            if (armed && _link != "connected")
                return new(false, "Freigabe erst möglich, wenn die Maschine verbunden ist.");
            if (armed && _mode == "usb" && !noJobConfirmed)
                return new(false, "Über USB erst bestätigen, dass am Touchscreen kein Auftrag läuft.");
            bool noToolhead = _lastRealState?.Toolhead == Toolhead.None;
            if (armed && noToolhead && !noToolheadConfirmed)
                return new(false, "Kein Werkzeugkopf gemeldet. Erst bestätigen, dass wirklich keiner montiert ist.");
            _profile = _profile with { NoToolheadConfirmed = armed && noToolhead };
            RebuildGuard();
            if (armed)
            {
                _armed = true;
                _alert = null;
                // Ein früherer Entzug darf neue Befehle nicht sofort wieder abbrechen.
                // Ein noch laufender Befehl behält sein altes, abgebrochenes Token.
                if (_stop.IsCancellationRequested)
                    _stop = new CancellationTokenSource();
            }
            else
            {
                Disarm();
            }
        }
        Log(armed ? "warn" : "info", armed ? "Bewegung freigegeben." : "Bewegung gesperrt.");
        return new(true, armed ? "Bewegung freigegeben." : "Bewegung gesperrt.");
    }

    public CommandResult SetMinZ(double minZ)
    {
        lock (_lock)
        {
            double maxZ = _profile.WorkVolumes.Values.Max(v => v.Z);
            if (!double.IsFinite(minZ) || minZ < 0 || minZ > maxZ)
                return new(false, $"Z-Untergrenze muss zwischen 0 und {maxZ} mm liegen.");
            _profile = _profile with { MinZMm = minZ };
            RebuildGuard();
        }
        Log("warn", $"Z-Untergrenze auf {minZ:0.##} mm gesetzt.");
        return new(true, "Z-Untergrenze gesetzt.");
    }

    /// <summary>Sperrt sofort und verwirft alles Wartende. Eine laufende Einzelbewegung des echten Geräts endet von selbst.</summary>
    public void Stop(bool log = true)
    {
        lock (_lock)
            Disarm();
        if (log)
            Log("warn", "STOPP. Bewegung gesperrt.");
    }

    /// <summary>
    /// Der einzige Weg, eine Freigabe zu entziehen: sperrt und bricht den laufenden Befehl ab,
    /// damit kein weiteres Teilstück folgt. Nur unter <see cref="_lock"/>.
    /// </summary>
    private void Disarm()
    {
        _armed = false;
        _stop.Cancel();
    }

    public Task<CommandResult> HomeAsync() => RunAsync(async (machine, ct) =>
    {
        var verdict = await machine.TryExecuteAsync(new Home(), ct);
        if (!verdict.Allowed)
            return Denied("Referenzfahrt", verdict);

        Log("info", "Referenzfahrt gestartet.");
        bool done = await WaitForAsync(
            machine, s => s.IsHomed && s.Activity == MachineActivity.Idle,
            TimeSpan.FromMinutes(2), requireStable: true, ct);
        if (!done)
            return LockOut("Referenzfahrt wurde nicht innerhalb von 2 Minuten als fertig gemeldet.");

        Log("info", "Referenzfahrt fertig.");
        AdoptHomeReference(await machine.GetStateAsync(ct));
        return new(true, "Referenzfahrt fertig.");
    });

    public Task<CommandResult> JogAsync(double dx, double dy, double dz, double feedrate) =>
        RunAsync((machine, ct) => StepAsync(machine, new Jog(dx, dy, dz, feedrate), ct));

    /// <summary>Fährt in Teilstücken von höchstens einer Schrittweite; zwischen den Stücken greift jeder Entzug der Freigabe.</summary>
    public Task<CommandResult> GotoAsync(double x, double y, double z, double feedrate) => RunAsync(async (machine, ct) =>
    {
        var target = new Position(x, y, z);
        SafetyGuard guard;
        lock (_lock) guard = _guard;

        // Das ganze Ziel prüfen, bevor sich irgendetwas bewegt.
        var whole = guard.Evaluate(await machine.GetStateAsync(ct), new MoveTo(target, feedrate));
        if (!whole.Allowed)
            return Denied($"Fahrt nach {target}", whole);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var position = (await machine.GetStateAsync(ct)).Position;
            double dx = target.X - position.X, dy = target.Y - position.Y, dz = target.Z - position.Z;
            double longest = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
            if (longest <= PositionTolerance / 2)
                return new(true, $"Ziel {target} erreicht.");

            double scale = Math.Min(1, guard.Profile.MaxJogStepMm / longest);
            var step = await StepAsync(machine, new Jog(dx * scale, dy * scale, dz * scale, feedrate), ct);
            if (!step.Ok)
                return step;
        }
    });

    public async Task<Snapshot> GetSnapshotAsync()
    {
        IMachineConnection? connection;
        MachineState? state;
        lock (_lock)
        {
            connection = _connection;
            state = _lastRealState;
        }
        if (connection is EmulatedMachine emulator)
            state = await emulator.GetStateAsync();

        lock (_lock)
        {
            var warnings = new List<string>();
            if (_alert is not null)
                warnings.Add(_alert);
            if (_link == "waiting")
                warnings.Add("Bitte die Verbindung am Touchscreen des Snapmaker bestätigen.");
            if (_link == "lost")
                warnings.Add("Verbindung zur Maschine verloren.");
            if (_real is not null && state is not null)
            {
                if (state.OriginOffset != Position.Origin)
                    warnings.Add("An der Maschine ist ein Arbeitsnullpunkt gesetzt. Vor weiten Fahrten klären, " +
                                 "ob die gemeldete Position Arbeits- oder Maschinenkoordinaten sind.");
                if (state.Toolhead == Toolhead.None)
                    warnings.Add("Kein Werkzeugkopf gemeldet. Die App kennt die Länge des Stifts nicht: " +
                                 "Z-Untergrenze erst senken, wenn der Abstand zum Bett gemessen ist.");
                if (_guard.CheckToolhead(state) is { } changed)
                    warnings.Add(changed.Reason);
                // Während eines eigenen Befehls ist "läuft" normal.
                if (state.Activity != MachineActivity.Idle && _busy == 0)
                    warnings.Add($"Maschine ist nicht im Leerlauf ({state.Activity}). Bewegung wird abgelehnt.");
            }

            var bounds = _profile.BoundsFor(state?.Toolhead ?? Toolhead.Printer3D);
            var home = _profile.HomePosition;
            return new Snapshot(
                _mode, _link, _host, _real?.Series, _real?.HeadType,
                _armed, _busy != 0,
                state is null ? null : ToDto(state),
                new LimitsDto(bounds.Min.X, bounds.Min.Y, bounds.Max.X, bounds.Max.Y, bounds.Max.Z, _profile.MinZMm, _profile.MaxJogStepMm,
                    _profile.MaxFeedrateMmPerMin, home.X, home.Y, home.Z),
                warnings, _log.ToArray(), _real?.LastRawStatus, _real?.Kits);
        }
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    /// <summary>Übernimmt die nach Home gemeldete Position als Bezugspunkt des Arbeitsraums (nur echtes Gerät).</summary>
    private void AdoptHomeReference(MachineState state)
    {
        string message;
        lock (_lock)
        {
            if (_real is null)
                return;
            bool usable = state.OriginOffset == Position.Origin && _profile.IsPlausibleHome(state.Position);
            _profile = _profile with
            {
                HomeReference = usable ? state.Position : null,
                HomedToolheadModel = state.ToolheadModel ?? _profile.HomedToolheadModel,
            };
            RebuildGuard();
            message = usable
                ? $"Home-Position {state.Position} als Bezugspunkt übernommen."
                : $"Home-Position {state.Position} nicht als Bezugspunkt übernommen (Nullpunkt-Versatz oder unerwarteter Wert).";
        }
        Log("info", message);
    }

    private async Task<CommandResult> StepAsync(SafeMachine machine, Jog jog, CancellationToken ct)
    {
        var before = await machine.GetStateAsync(ct);
        var verdict = await machine.TryExecuteAsync(jog, ct);
        string label = $"Schritt X{jog.Dx:+0.###;-0.###;0} Y{jog.Dy:+0.###;-0.###;0} Z{jog.Dz:+0.###;-0.###;0}";
        if (!verdict.Allowed)
            return Denied(label, verdict);

        var expected = jog.From(before.Position);
        var travelTime = TimeSpan.FromSeconds(jog.Distance / jog.FeedrateMmPerMin * 60) + MoveGrace;
        bool reached = await WaitForAsync(
            machine, s => s.Position.DistanceTo(expected) <= PositionTolerance,
            travelTime, requireStable: false, ct);
        if (!reached)
        {
            var actual = (await machine.GetStateAsync(ct)).Position;
            return LockOut($"Soll/Ist-Abweichung nach {label}: erwartet {expected}, gemeldet {actual}. " +
                        "Bewegung gesperrt, Koordinaten an der Maschine prüfen.");
        }

        Log("info", $"{label} → {expected}");
        return new(true, $"Position {expected}");
    }

    private async Task<bool> WaitForAsync(
        SafeMachine machine, Func<MachineState, bool> done, TimeSpan timeout, bool requireStable, CancellationToken ct)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Min(150, PollInterval.TotalMilliseconds));
        var deadline = DateTime.UtcNow + timeout;
        Position? previous = null;
        while (true)
        {
            var state = await machine.GetStateAsync(ct);
            // "Stabil" heißt: zwei Abfragen hintereinander dieselbe Position, die Achsen stehen also.
            if (done(state) && (!requireStable || previous == state.Position))
                return true;
            previous = state.Position;
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(requireStable ? interval * 3 : interval, ct);
        }
    }

    private async Task<CommandResult> RunAsync(Func<SafeMachine, CancellationToken, Task<CommandResult>> action)
    {
        SafeMachine machine;
        CancellationToken ct;
        lock (_lock)
        {
            if (_machine is null || _link != "connected")
                return new(false, "Nicht verbunden.");
            if (!_armed)
                return new(false, "Bewegung ist gesperrt. Erst freigeben.");
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                return new(false, "Es läuft noch ein Befehl.");
            machine = _machine;
            ct = _stop.Token;
        }

        try
        {
            return await action(machine, ct);
        }
        catch (OperationCanceledException)
        {
            return new(false, "Gestoppt.");
        }
        catch (MachineConnectionException ex)
        {
            return LockOut($"Verbindungsfehler: {ex.Message}");
        }
        catch (Exception ex)
        {
            // Nach einem unerwarteten Fehler ist unklar, was die Maschine tut: lieber sperren.
            return LockOut($"Unerwarteter Fehler: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private async Task PollLoopAsync(IDeviceConnection real, string host, CancellationToken ct)
    {
        int errors = 0;
        bool confirmed = false;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var state = await real.TryGetStateAsync(ct);
                errors = 0;
                bool justConfirmed = state is not null && !confirmed;
                if (justConfirmed)
                {
                    // Token sichern, bevor die Verbindung als bestätigt gilt: Wer "verbunden" sieht, findet es vor.
                    confirmed = true;
                    if (real is SnapmakerHttpConnection wifi)
                        tokens.Set(host, wifi.Token);
                }
                bool headChanged = false;
                lock (_lock)
                {
                    if (_real != real)
                        return;
                    if (state is not null)
                        headChanged = TrackState(state);
                    _link = state is null ? "waiting" : "connected";
                }
                if (headChanged)
                {
                    // Gerade hat jemand an der Maschine gearbeitet: Freigabe zurücknehmen.
                    Stop(log: false);
                    Log("warn", $"Werkzeugkopf gewechselt: {state?.ToolheadModel}. Bewegung gesperrt, zuerst Home ausführen.");
                }
                if (real is SnapmakerSerialConnection usb && usb.TakeExternalMovement())
                {
                    LockOut("Die Maschine hat sich ohne Befehl der App bewegt. Bewegung gesperrt, am Touchscreen prüfen.");
                }
                if (justConfirmed && real is SnapmakerHttpConnection)
                    Log("info", "Verbindung bestätigt. Bewegung ist gesperrt, bis sie freigegeben wird.");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // Bewusst jeder Fehler: Endet diese Schleife, bleibt die Anzeige auf "verbunden" stehen,
                // und niemand merkt, dass die Maschine nicht mehr überwacht wird.
                if (++errors == 3)
                {
                    lock (_lock)
                    {
                        _link = "lost";
                        Disarm();
                    }
                    Log("error", $"Verbindung verloren: {ex.Message}");
                }
            }

            try
            {
                await Task.Delay(PollInterval, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Übernimmt ein echtes Gerät, gesperrt, und beginnt mit der Überwachung. Nur unter <see cref="_lock"/>.</summary>
    private void AttachDevice(IDeviceConnection device, string mode, string address)
    {
        _profile = _profile with { MinZMm = DefaultRealMinZ };
        _real = device;
        Attach(device, mode, address);
        _armed = false;
        _pollCts = new CancellationTokenSource();
        var ct = _pollCts.Token;
        _pollTask = Task.Run(() => PollLoopAsync(device, address, ct));
    }

    /// <summary>
    /// Merkt sich den gemeldeten Zustand und passt die Grenzen an. Nur unter <see cref="_lock"/>.
    /// Liefert <c>true</c>, wenn seit der letzten Meldung ein anderer Kopf montiert wurde.
    /// </summary>
    private bool TrackState(MachineState state)
    {
        var previous = _lastRealState;
        _lastRealState = state;

        var profile = _profile with { HomedToolheadModel = _profile.HomedToolheadModel ?? state.ToolheadModel };
        // Nicht mehr referenziert oder Nullpunkt verstellt: der Bezugspunkt gilt nicht mehr.
        if (!state.IsHomed || state.OriginOffset != Position.Origin)
            profile = profile with { HomeReference = null };
        if (state.Toolhead != Toolhead.None)
            profile = profile with { NoToolheadConfirmed = false };
        else if (previous?.Toolhead != Toolhead.None)
            // Kopf gerade abgenommen: Untergrenze anheben, bis der Mensch sie bewusst senkt.
            profile = profile with { MinZMm = Math.Max(profile.MinZMm, DefaultNoToolheadMinZ) };
        if (profile != _profile)
        {
            _profile = profile;
            RebuildGuard();
        }
        return _guard.CheckToolhead(state) is not null && state.ToolheadModel != previous?.ToolheadModel;
    }

    private void Attach(IMachineConnection connection, string mode, string? host)
    {
        _connection = connection;
        _mode = mode;
        _host = host;
        _alert = null;
        _stop = new CancellationTokenSource();
        RebuildGuard();
    }

    private void RebuildGuard()
    {
        _guard = new SafetyGuard(_profile);
        _machine = _connection is null ? null : new SafeMachine(_connection, _guard);
    }

    private CommandResult Denied(string label, SafetyVerdict verdict)
    {
        Log("warn", $"{label} abgelehnt: {verdict.Reason}");
        return new(false, verdict.Reason);
    }

    private CommandResult LockOut(string message)
    {
        lock (_lock)
        {
            _alert = message;
            Disarm();
        }
        Log("error", message);
        return new(false, message);
    }

    private void Log(string level, string text)
    {
        lock (_lock)
        {
            _log.Add(new LogEntry(DateTimeOffset.Now, level, text));
            if (_log.Count > MaxLogEntries)
                _log.RemoveAt(0);
        }
    }

    private static StateDto ToDto(MachineState s) => new(
        Finite(s.Position.X), Finite(s.Position.Y), Finite(s.Position.Z),
        s.IsHomed, s.Toolhead.ToString(), s.Activity.ToString(),
        s.OriginOffset.X, s.OriginOffset.Y, s.OriginOffset.Z, s.EnclosureClosed,
        s.ToolheadModel, s.EnclosurePresent);

    private static double? Finite(double v) => double.IsFinite(v) ? v : null;
}
