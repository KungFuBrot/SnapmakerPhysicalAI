using System.Globalization;
using System.Net;
using System.Text.Json;
using Snapmaker.Core.Machine;

namespace Snapmaker.Core.Connection;

public sealed class MachineConnectionException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// WLAN-Verbindung zum Snapmaker 2.0 über dieselbe HTTP-Schnittstelle, die Luban nutzt
/// (Port 8080, /api/v1). Ablauf und Felder: docs/phase-1.md.
/// Am echten Gerät noch nicht erprobt; die Antworten werden deshalb nachsichtig gelesen
/// und der Rohstatus bleibt über <see cref="LastRawStatus"/> sichtbar.
/// </summary>
public sealed class SnapmakerHttpConnection : IDeviceConnection
{
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ExecuteTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly Uri _base;
    private Toolhead _toolhead = Toolhead.Printer3D;
    private string? _firstToolheadId;

    /// <param name="http">Client ohne eigenes Timeout-Verhalten; Zeitgrenzen setzt diese Klasse je Aufruf.</param>
    /// <param name="host">IP oder Name, optional mit Port (Standard 8080).</param>
    /// <param name="token">Token einer früheren Verbindung; spart die Bestätigung am Touchscreen.</param>
    public SnapmakerHttpConnection(HttpClient http, string host, string? token = null)
    {
        _http = http;
        host = host.Trim();
        if (!host.Contains("://"))
            host = "http://" + host;
        var uri = new UriBuilder(host);
        if (uri.Uri.IsDefaultPort && !host.EndsWith(":80"))
            uri.Port = 8080;
        _base = new Uri(uri.Uri, "/api/v1/");
        Token = token ?? "";
    }

    public string Token { get; private set; }

    public string? Series { get; private set; }

    public int? HeadType { get; private set; }

    public string? LastRawStatus { get; private set; }

    /// <summary>Über WLAN ist keine Abfrage bekannt.</summary>
    public IReadOnlyList<string>? Kits => null;

    /// <summary>Meldet sich an. Danach <see cref="TryGetStateAsync"/> wiederholen, bis die Bestätigung da ist.</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, "connect", Form(), StatusTimeout, ct);
        if (response.StatusCode == HttpStatusCode.Forbidden && Token.Length > 0)
        {
            // Altes Token wird nicht mehr anerkannt: ohne Token neu anmelden.
            Token = "";
            await ConnectAsync(ct);
            return;
        }
        if (!response.IsSuccessStatusCode)
            throw new MachineConnectionException($"Anmeldung abgelehnt (HTTP {(int)response.StatusCode}).");

        var body = await response.Content.ReadAsStringAsync(ct);
        if (TryParse(body) is not { } json)
            return;
        using (json)
        {
            var root = json.RootElement;
            if (GetString(root, "token") is { Length: > 0 } token)
                Token = token;
            Series = GetString(root, "series");
            if (GetNumber(root, "headType") is { } head)
            {
                HeadType = (int)head;
                _toolhead = ToolheadFromHeadType(HeadType.Value);
            }
        }
    }

    /// <summary>
    /// Fragt den Zustand ab. Liefert <c>null</c>, solange am Touchscreen noch nicht bestätigt wurde (HTTP 204).
    /// Dient zugleich als Lebenszeichen; die Maschine erwartet es regelmäßig.
    /// </summary>
    public async Task<MachineState?> TryGetStateAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(
            HttpMethod.Get, $"status?token={Uri.EscapeDataString(Token)}", null, StatusTimeout, ct);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new MachineConnectionException($"Zustandsabfrage abgelehnt (HTTP {(int)response.StatusCode}).");

        var body = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body) || body.Trim() == "{}")
            return null;
        LastRawStatus = body;
        var state = ParseStatus(body, _toolhead);
        // headType kommt nur beim Anmelden. Meldet der Status später eine andere Kennung, gilt diese.
        _firstToolheadId ??= state.ToolheadModel;
        return state.ToolheadModel == _firstToolheadId || state.ToolheadModel is null
            ? state with { ToolheadModel = ModelFromHeadType(HeadType) ?? state.ToolheadModel }
            : state;
    }

    public async Task<MachineState> GetStateAsync(CancellationToken ct = default) =>
        await TryGetStateAsync(ct)
        ?? throw new MachineConnectionException("Die Maschine wartet noch auf die Bestätigung am Touchscreen.");

    public async Task ExecuteAsync(MachineCommand command, CancellationToken ct = default)
    {
        // Eine Zeile je Aufruf, in Reihenfolge. Bricht eine Zeile ab, folgt keine weitere.
        foreach (var line in command.ToGCode().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var response = await SendAsync(
                HttpMethod.Post, "execute_code", Form(("code", line)), ExecuteTimeout, ct);
            if (!response.IsSuccessStatusCode)
                throw new MachineConnectionException(
                    $"Maschine hat \"{line}\" nicht angenommen (HTTP {(int)response.StatusCode}).");
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (Token.Length == 0)
            return;
        using var response = await SendAsync(HttpMethod.Post, "disconnect", Form(), StatusTimeout, ct);
    }

    /// <summary>
    /// Liest die Statusantwort. Unbekannte oder fehlende Felder führen zum vorsichtigeren Wert.
    /// Ist sie gar kein JSON-Objekt, zählt sie wie eine ausgebliebene Antwort.
    /// </summary>
    public static MachineState ParseStatus(string json, Toolhead fallbackToolhead)
    {
        using var doc = TryParse(json)
            ?? throw new MachineConnectionException("Die Statusantwort der Maschine ist unlesbar.");
        var root = doc.RootElement;

        var activity = GetString(root, "status")?.ToUpperInvariant() switch
        {
            "IDLE" => MachineActivity.Idle,
            "RUNNING" => MachineActivity.Running,
            "PAUSED" => MachineActivity.Paused,
            _ => MachineActivity.Unknown,
        };

        var toolhead = GetString(root, "toolHead")?.ToUpperInvariant() switch
        {
            { } t when t.Contains("LASER") => Toolhead.Laser,
            { } t when t.Contains("CNC") => Toolhead.Cnc,
            { } t when t.Contains("PRINT") => Toolhead.Printer3D,
            _ => fallbackToolhead,
        };

        // Ohne Meldung gilt die Tür als offen, damit der Laser gesperrt bleibt.
        bool doorOpen = GetBool(root, "isEnclosureDoorOpen") ?? true;

        return new MachineState(
            toolhead,
            IsHomed: GetBool(root, "homed") ?? false,
            Position: new Position(
                GetNumber(root, "x") ?? double.NaN,
                GetNumber(root, "y") ?? double.NaN,
                GetNumber(root, "z") ?? double.NaN),
            LaserPowerPercent: GetNumber(root, "laserPower") ?? 0,
            EnclosureClosed: !doorOpen)
        {
            Activity = activity,
            ToolheadModel = GetString(root, "toolHead"),
            EnclosurePresent = GetBool(root, "isEnclosureDoorOpen") is null ? null : true,
            OriginOffset = new Position(
                GetNumber(root, "offsetX") ?? 0,
                GetNumber(root, "offsetY") ?? 0,
                GetNumber(root, "offsetZ") ?? 0),
        };
    }

    public static Toolhead ToolheadFromHeadType(int headType) => headType switch
    {
        2 or 8 => Toolhead.Cnc,
        3 or 4 or 6 or 7 or 9 => Toolhead.Laser,
        _ => Toolhead.Printer3D,
    };

    public static string? ModelFromHeadType(int? headType) => headType switch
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

    private FormUrlEncodedContent Form(params (string Key, string Value)[] fields)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        if (Token.Length > 0)
            pairs.Add(new("token", Token));
        pairs.AddRange(fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));
        return new FormUrlEncodedContent(pairs);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, HttpContent? content, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(_base, path)) { Content = content };
            return await _http.SendAsync(request, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new MachineConnectionException($"Keine Antwort von {_base.Host} innerhalb von {timeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException ex)
        {
            throw new MachineConnectionException($"{_base.Host} ist nicht erreichbar: {ex.Message}", ex);
        }
    }

    private static JsonDocument? TryParse(string body)
    {
        try
        {
            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc;
            doc.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? GetNumber(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var v))
            return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(
                v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }

    private static bool? GetBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var v))
            return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.GetDouble() != 0,
            JsonValueKind.String => v.GetString()?.ToLowerInvariant() is "true" or "1",
            _ => null,
        };
    }
}
