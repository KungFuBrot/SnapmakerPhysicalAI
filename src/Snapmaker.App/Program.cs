using Snapmaker.App;
using Snapmaker.App.Components;

var builder = WebApplication.CreateBuilder(args);

// Die App steuert eine Maschine und hat keine Anmeldung: ohne ausdrückliche Einstellung nur vom eigenen Rechner
// erreichbar. Für das Smartphone im selben WLAN: mit --urls http://0.0.0.0:5350 starten (siehe docs/phase-1.md).
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://localhost:5350");

// Auch bei "dotnet run" ohne Development-Umgebung die Skripte des Frameworks ausliefern (blazor.web.js).
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton(new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
builder.Services.AddSingleton(TokenStore.Default);
// Eine Sitzung für alle Browser: PC und Smartphone sehen und steuern dieselbe Maschine.
builder.Services.AddSingleton<MachineSession>();

var app = builder.Build();

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
