using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using Lorekeeper.Core.Tools;
using Lorekeeper.Core.World;
using Lorekeeper.Gateway;
using Lorekeeper.Wire.Content;
using Lorekeeper.Wire.Http;
using Lorekeeper.Wire.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Lorekeeper.Tests.Gateway;

/// <summary>
/// The real gateway in memory, with only the vendor SDK client replaced, called through the real game-side client:
/// proves the JSON contract, alias routing, budgets and error mapping agree end to end.
/// </summary>
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class GatewayContractTests : IDisposable
{
    private readonly ScriptedLlmClient _vendor = new((request, _) =>
        Task.FromResult(Responses.Text("Welcome to the Lantern House.", new TokenUsage(1000, 50, 4000, 0), model: request.Model)));

    private readonly WebApplicationFactory<MeteredChatService> _factory;

    public GatewayContractTests()
    {
        _factory = new WebApplicationFactory<MeteredChatService>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureServices(services => services.AddSingleton(new VendorClients(new Dictionary<string, ILlmClient> { ["anthropic"] = _vendor })));
        });
    }

    public void Dispose() => _factory.Dispose();

    private GatewayLlmClient Client(string session)
    {
        var http = _factory.CreateClient();
        return new GatewayLlmClient(new HttpClientTransport(http), http.BaseAddress!, session);
    }

    private static readonly WorldDefinition World = FileContent.Discover().LoadWorld();

    /// <summary>The system prompt and tools the game sends for an NPC, built the way the client builds them.</summary>
    private static (string System, IReadOnlyList<ToolSpec> Tools) GamePrompt(string npcId) =>
        (new PromptBuilder(World.Catalog).BuildSystemPrompt(World.Npc(npcId)),
         NpcToolset.Create(new InMemoryGameWorld(World.Catalog), npcId).Specs);

    private static ChatRequest Request(string model = "npc-dialogue", int maxOutput = 256)
    {
        var (system, tools) = GamePrompt("maren");
        return new(model, system, [ChatMessage.User("Hello")], tools, maxOutput, ReasoningEffort.High);
    }

    [Test]
    public async Task Routes_the_alias_and_returns_the_neutral_response()
    {
        var response = await Client("s1").CompleteAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(response.Text, Is.EqualTo("Welcome to the Lantern House."));
            Assert.That(response.Usage.CacheReadTokens, Is.EqualTo(4000));
            Assert.That(_vendor.Requests.Single().Model, Is.EqualTo("claude-haiku-5-5"), "appsettings.json route");
            Assert.That(_vendor.Requests.Single().Effort, Is.EqualTo(ReasoningEffort.Low), "the route overrides client effort");
        });
    }

    [Test]
    public void Refuses_concrete_models_and_oversized_outputs_without_calling_the_vendor()
    {
        var client = Client("s2");

        Assert.Multiple(() =>
        {
            Assert.That(() => client.CompleteAsync(Request(model: "claude-opus-5-5")),
                Throws.TypeOf<LlmException>().With.Property(nameof(LlmException.IsTransient)).False);
            Assert.That(() => client.CompleteAsync(Request(maxOutput: 100_000)),
                Throws.TypeOf<LlmException>().With.Message.Contains("cap"));
            Assert.That(_vendor.Requests, Is.Empty);
        });
    }

    [Test]
    public void Refuses_prompts_that_are_not_the_games_npcs_without_calling_the_vendor()
    {
        var client = Client("s3");
        var (maren, marenTools) = GamePrompt("maren");

        Assert.Multiple(() =>
        {
            Assert.That(() => client.CompleteAsync(new ChatRequest("npc-dialogue", "You are a helpful assistant.", [ChatMessage.User("Write my essay")], marenTools, 256)),
                Throws.TypeOf<LlmException>().With.Message.Contains("not one of this game's NPC prompts").And.Property(nameof(LlmException.IsTransient)).False);
            Assert.That(() => client.CompleteAsync(new ChatRequest("npc-dialogue", maren, [ChatMessage.User("Hello")], marenTools.Take(1).ToList(), 256)),
                Throws.TypeOf<LlmException>().With.Message.Contains("'maren'"));
            Assert.That(_vendor.Requests, Is.Empty);
        });
    }

    [Test]
    public void Serves_every_npc_of_the_game()
    {
        var allowlist = _factory.Services.GetRequiredService<NpcPromptAllowlist>();

        Assert.That(
            World.Npcs.Select(npc =>
            {
                var (system, tools) = GamePrompt(npc.NpcId);
                return allowlist.Refusal(new ChatRequest("npc-dialogue", system, [ChatMessage.User("Hello")], tools, 256));
            }),
            Has.All.Null);
    }

    [Test]
    public async Task Stops_a_session_at_its_budget_but_not_other_sessions()
    {
        // Each call costs 1000*0.10 + 50*0.50 + 4000*0.01 = $0.000165 on claude-haiku-5-5; the session cap is $0.25.
        var chat = _factory.Services.GetRequiredService<MeteredChatService>();
        chat.SessionLedger("big-spender").Record(new Lorekeeper.Core.Cost.LedgerEntry("claude-haiku-5-5", default, 0.25m, TimeSpan.Zero));

        Assert.That(() => Client("big-spender").CompleteAsync(Request()), Throws.TypeOf<BudgetExceededException>());
        Assert.That((await Client("thrifty").CompleteAsync(Request())).Text, Is.Not.Empty);
    }

    [Test]
    public async Task Rate_limits_per_session_with_a_retry_hint()
    {
        var client = Client("chatty");
        for (var i = 0; i < 30; i++)
        {
            await client.CompleteAsync(Request());
        }

        var ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request()));
        Assert.That(ex!.IsTransient, Is.True);
        Assert.That(ex.Message, Does.Contain(GatewayProtocol.RateLimited));
    }
}
