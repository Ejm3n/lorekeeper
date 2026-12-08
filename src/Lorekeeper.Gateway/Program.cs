using Lorekeeper.Gateway;

var builder = WebApplication.CreateBuilder(args);
var options = builder.Services.AddLorekeeperGateway(builder.Configuration);

var app = builder.Build();

// Resolve the chat service now so a bad route, a missing key or an unpriced model fails the deploy, not a player.
_ = app.Services.GetRequiredService<MeteredChatService>();

app.UseRateLimiter();
app.MapGet("/healthz", () => Results.Ok());
app.MapChat(options);
app.Run();

/// <summary>Entry point; public so integration tests can host the gateway in memory.</summary>
public partial class Program
{
}
