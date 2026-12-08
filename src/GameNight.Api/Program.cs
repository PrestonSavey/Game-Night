using GameNight.Api.Hubs;
using GameNight.Application;
using GameNight.Application.Games;
using GameNight.Application.Security;
using GameNight.Application.Sessions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();
builder.Services.AddGameNight();

// Rejoin tokens are signed with a key. Left alone, AddGameNight generates a random one every
// time the process starts, which means a restart or redeploy silently invalidates every
// player's saved seat. In production, supply a stable key (base64, at least 32 bytes) so a phone that
// was mid-game can still reclaim its seat. Registering again here replaces the default.
var rejoinKey = builder.Configuration["RejoinTokens:Key"];
if (!string.IsNullOrWhiteSpace(rejoinKey))
{
    builder.Services.AddSingleton<IRejoinTokenService>(
        new RejoinTokenService(Convert.FromBase64String(rejoinKey)));
}

// The transport supplies the runtime's way of talking back to clients.
builder.Services.AddSingleton<ISessionBroadcaster, SignalRBroadcaster>();

const string ClientCors = "client";
var allowedOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? new[] { "http://localhost:5173" };

builder.Services.AddCors(options => options.AddPolicy(ClientCors, policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    // Required for the SignalR WebSocket handshake from a different origin.
    .AllowCredentials()));

var app = builder.Build();

if (string.IsNullOrWhiteSpace(rejoinKey) && !app.Environment.IsDevelopment())
{
    app.Logger.LogWarning(
        "RejoinTokens:Key is not set. Seats will not survive a restart. " +
        "Set the RejoinTokens__Key environment variable to a base64 value of at least 32 bytes.");
}

app.UseCors(ClientCors);

app.MapHub<GameHub>("/hub/game");

// Container Apps probes this. Keep it cheap and dependency-free.
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/modes", (IGameModeRegistry modes) => Results.Ok(modes.All));

app.Run();
