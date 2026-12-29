using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Web;

namespace Snapmaker.Tests;

/// <summary>
/// Nachgebaute Gegenstelle für die WLAN-Schnittstelle des Snapmaker 2.0, so wie Luban sie benutzt.
/// Ersetzt kein Gerät: Sie prüft, dass unser Code den dokumentierten Ablauf einhält.
/// </summary>
public sealed partial class FakeSnapmaker : HttpMessageHandler
{
    public const string IssuedToken = "test-token";

    private bool _relative;

    public double X { get; set; } = 10;
    public double Y { get; set; } = 20;
    public double Z { get; set; } = 100;
    public bool Homed { get; set; }
    public string Status { get; set; } = "IDLE";
    public double OffsetX { get; set; }

    /// <summary>So viele Statusabfragen werden mit 204 beantwortet (Touchscreen noch nicht bestätigt).</summary>
    public int PendingConfirmations { get; set; }

    /// <summary>Maschine nimmt Fahrbefehle an, bewegt sich aber nicht (falsche Koordinatenannahme o. Ä.).</summary>
    public bool IgnoreMoves { get; set; }

    /// <summary>Solange diese Aufgabe offen ist, bleibt die Antwort auf Fahrbefehle aus (Maschine fährt noch).</summary>
    public Task MovesHeldUntil { get; set; } = Task.CompletedTask;

    /// <summary>Statt des Zustands kommt dieser Text, z. B. eine abgeschnittene Antwort.</summary>
    public string? GarbledStatus { get; set; }

    public List<string> ReceivedCode { get; } = [];
    public List<string> Requests { get; } = [];

    public HttpClient CreateClient() => new(this) { Timeout = Timeout.InfiniteTimeSpan };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        var form = HttpUtility.ParseQueryString(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
        var query = HttpUtility.ParseQueryString(request.RequestUri.Query);

        // Zustandsabfrage und Befehle kommen gleichzeitig aus verschiedenen Threads.
        HttpResponseMessage response;
        lock (Requests)
        {
            Requests.Add($"{request.Method} {request.RequestUri.Authority}{path}");
            response = Handle(path, form, query);
        }
        if (form["code"]?.StartsWith("G1") == true)
            await MovesHeldUntil.WaitAsync(ct);
        return response;
    }

    private HttpResponseMessage Handle(
        string path, System.Collections.Specialized.NameValueCollection form,
        System.Collections.Specialized.NameValueCollection query)
    {
        switch (path)
        {
            case "/api/v1/connect":
                return Json($$"""{"token":"{{IssuedToken}}","series":"Snapmaker 2.0 A350","headType":1}""");

            case "/api/v1/status":
                if (query["token"] != IssuedToken)
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                if (PendingConfirmations > 0)
                {
                    PendingConfirmations--;
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (GarbledStatus is { } garbled)
                    return Json(garbled);
                return Json(string.Create(CultureInfo.InvariantCulture,
                    $$"""{"status":"{{Status}}","x":{{X}},"y":{{Y}},"z":{{Z}},"homed":{{(Homed ? "true" : "false")}},"offsetX":{{OffsetX}},"offsetY":0,"offsetZ":0,"toolHead":"TOOLHEAD_3DPRINTING_1"}"""));

            case "/api/v1/execute_code":
                if (form["token"] != IssuedToken)
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                Run(form["code"] ?? "");
                return Json("""{"code":200}""");

            case "/api/v1/disconnect":
                return Json("{}");

            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private void Run(string line)
    {
        ReceivedCode.Add(line);
        switch (line.Split(' ')[0])
        {
            case "G28":
                Homed = true;
                (X, Y, Z) = (0, 0, 330);
                break;
            case "G91":
                _relative = true;
                break;
            case "G90":
                _relative = false;
                break;
            case "G0" or "G1" when !IgnoreMoves:
                X = Axis(line, 'X', X);
                Y = Axis(line, 'Y', Y);
                Z = Axis(line, 'Z', Z);
                break;
        }
    }

    private double Axis(string line, char axis, double current)
    {
        var match = Word().Matches(line).FirstOrDefault(m => m.Groups[1].Value[0] == axis);
        if (match is null)
            return current;
        double value = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return _relative ? current + value : value;
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    [GeneratedRegex(@"([XYZ])(-?\d+(?:\.\d+)?)")]
    private static partial Regex Word();
}
