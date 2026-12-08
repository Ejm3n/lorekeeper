using Lorekeeper.Core.Llm;
using Lorekeeper.Wire.Http;
using Lorekeeper.Wire.Json;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Tests.Wire;

public class ChatJsonCodecTests
{
    private static ChatRequest FullRequest() => new(
        "npc-dialogue",
        "You are Maren.",
        [
            ChatMessage.User("Hello"),
            new ChatMessage(ChatRole.Assistant,
            [
                new OpaqueBlock("anthropic", "thinking", new Dictionary<string, string> { ["thinking"] = "hm", ["signature"] = "sig" }),
                new TextBlock("One moment."),
                new ToolCallBlock("call_1", "give_item", new ToolArguments(new Dictionary<string, object?> { ["item_id"] = "salt-bread", ["count"] = 2L, ["urgent"] = true })),
            ]),
            new ChatMessage(ChatRole.User, [new ToolResultBlock("call_1", "No such item.", isError: true)]),
        ],
        [new ToolSpec("give_item", "Give an item.", [new ToolParameter("item_id", ParameterType.String, "Item.", allowedValues: ["salt-bread"])])],
        512,
        ReasoningEffort.High,
        CachePolicy.StablePrefix,
        ToolChoice.None);

    [Test]
    public void Request_survives_a_round_trip_with_every_block_type()
    {
        var json = ChatJsonCodec.EncodeRequest(FullRequest());
        var again = ChatJsonCodec.EncodeRequest(ChatJsonCodec.DecodeRequest(JObject.Parse(json.ToString())));

        Assert.That(JToken.DeepEquals(json, again), Is.True, again.ToString());
    }

    [Test]
    public void Enums_and_fields_use_snake_case_on_the_wire()
    {
        var json = ChatJsonCodec.EncodeRequest(FullRequest()).ToString();

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("\"tool_choice\": \"none\""));
            Assert.That(json, Does.Contain("\"cache_policy\": \"stable_prefix\""));
            Assert.That(json, Does.Contain("\"type\": \"tool_call\""));
        });
    }

    [Test]
    public void Response_survives_a_round_trip()
    {
        var response = new ChatResponse(
            [new TextBlock("Here."), new ToolCallBlock("c", "check_traveller", ToolArguments.Empty)],
            StopReason.ToolUse,
            new TokenUsage(100, 20, 800, 50),
            "claude-haiku-5-5",
            TimeSpan.FromMilliseconds(420));

        var json = ChatJsonCodec.EncodeResponse(response);
        var decoded = ChatJsonCodec.DecodeResponse(JObject.Parse(json.ToString()));

        Assert.Multiple(() =>
        {
            Assert.That(decoded.Usage, Is.EqualTo(response.Usage));
            Assert.That(decoded.StopReason, Is.EqualTo(StopReason.ToolUse));
            Assert.That(decoded.ToolCalls.Single().Name, Is.EqualTo("check_traveller"));
            Assert.That(JToken.DeepEquals(json, ChatJsonCodec.EncodeResponse(decoded)), Is.True);
        });
    }

    [Test]
    public void Unknown_block_types_are_rejected()
    {
        var json = ChatJsonCodec.EncodeRequest(FullRequest());
        json["messages"]![0]!["content"]![0]!["type"] = "image";

        Assert.That(() => ChatJsonCodec.DecodeRequest(json), Throws.TypeOf<FormatException>());
    }
}

public class GatewayErrorMappingTests
{
    [Test]
    public void Budget_errors_are_never_retried()
    {
        var ex = GatewayLlmClient.ToException(new HttpResult(402, GatewayProtocol.ErrorBody(GatewayProtocol.BudgetExceeded, "Session budget spent.")));

        Assert.That(ex, Is.TypeOf<BudgetExceededException>());
        Assert.That(ex.IsTransient, Is.False);
    }

    [Test]
    public void Rate_limits_are_transient_and_keep_the_server_hint()
    {
        var ex = GatewayLlmClient.ToException(new HttpResult(429, GatewayProtocol.ErrorBody(GatewayProtocol.RateLimited, "slow down"), TimeSpan.FromSeconds(2)));

        Assert.That(ex.IsTransient, Is.True);
        Assert.That(ex.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(2)));
    }

    [TestCase(400, false)]
    [TestCase(422, false)]
    [TestCase(503, true)]
    public void Status_decides_whether_to_retry(int status, bool transient)
    {
        var ex = GatewayLlmClient.ToException(new HttpResult(status, GatewayProtocol.ErrorBody(GatewayProtocol.Upstream, "x")));

        Assert.That(ex.IsTransient, Is.EqualTo(transient));
    }

    [Test]
    public void A_non_json_error_page_keeps_its_text()
    {
        var ex = GatewayLlmClient.ToException(new HttpResult(502, "<html>Bad Gateway</html>"));

        Assert.That(ex.IsTransient, Is.True);
        Assert.That(ex.Message, Does.Contain("Bad Gateway"));
    }
}
