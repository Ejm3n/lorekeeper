using System.ClientModel.Primitives;
using System.Text.Json;
using Anthropic.Models.Messages;
using Lorekeeper.Core.Llm;
using Lorekeeper.Providers;
using OpenAI.Chat;
using ChatMessage = Lorekeeper.Core.Llm.ChatMessage;
using StopReason = Lorekeeper.Core.Llm.StopReason;

namespace Lorekeeper.Tests.Providers;

public class AnthropicMapperTests
{
    // A response as the Messages API returns it, deserialized by the SDK itself.
    private const string MessageJson = """
        {
          "id": "msg_01", "type": "message", "role": "assistant", "model": "claude-haiku-5-5",
          "content": [
            { "type": "thinking", "thinking": "She is hungry.", "signature": "sig-1" },
            { "type": "text", "text": "Sit down." },
            { "type": "tool_use", "id": "toolu_01", "name": "give_item", "input": { "item_id": "salt-bread" } }
          ],
          "stop_reason": "tool_use", "stop_sequence": null,
          "usage": { "input_tokens": 120, "output_tokens": 40, "cache_read_input_tokens": 900, "cache_creation_input_tokens": 60 }
        }
        """;

    [Test]
    public void Maps_a_real_message_shape_into_the_neutral_model()
    {
        var raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(MessageJson)!;
        var response = AnthropicMapper.FromMessage(Message.FromRawUnchecked(raw), TimeSpan.FromMilliseconds(300));

        Assert.Multiple(() =>
        {
            Assert.That(response.StopReason, Is.EqualTo(StopReason.ToolUse), "the wire string, not the enum's C# name");
            Assert.That(response.Model, Is.EqualTo("claude-haiku-5-5"));
            Assert.That(response.Usage, Is.EqualTo(new TokenUsage(120, 40, 900, 60)), "Anthropic input already excludes cache tokens");
            Assert.That(response.Content[0], Is.TypeOf<OpaqueBlock>(), "signed thinking is kept for replay");
            Assert.That(response.Text, Is.EqualTo("Sit down."));
            Assert.That(response.ToolCalls.Single().Arguments.TryGetString("item_id", out var item) ? item : null, Is.EqualTo("salt-bread"));
        });
    }

    [TestCase("end_turn", StopReason.EndTurn)]
    [TestCase("tool_use", StopReason.ToolUse)]
    [TestCase("max_tokens", StopReason.MaxTokens)]
    [TestCase("refusal", StopReason.Refusal)]
    [TestCase("pause_turn", StopReason.Other)]
    public void Maps_stop_reasons(string wire, StopReason expected)
    {
        Assert.That(AnthropicMapper.MapStopReason(wire), Is.EqualTo(expected));
    }
}

public class OpenAIMapperTests
{
    private const string CompletionJson = """
        {
          "id": "chatcmpl-1", "object": "chat.completion", "created": 1765000000, "model": "gpt-6-luna-2026-10-01",
          "choices": [{
            "index": 0, "finish_reason": "tool_calls",
            "message": { "role": "assistant", "content": null,
              "tool_calls": [{ "id": "call_1", "type": "function", "function": { "name": "give_item", "arguments": "{\"item_id\":\"salt-bread\"}" } }] }
          }],
          "usage": { "prompt_tokens": 1200, "completion_tokens": 30, "total_tokens": 1230, "prompt_tokens_details": { "cached_tokens": 1024 } }
        }
        """;

    [Test]
    public void Splits_cached_tokens_out_of_prompt_tokens()
    {
        var completion = ModelReaderWriter.Read<ChatCompletion>(BinaryData.FromString(CompletionJson))!;
        var response = OpenAIMapper.FromCompletion(completion, TimeSpan.Zero);

        Assert.Multiple(() =>
        {
            // OpenAI's prompt_tokens includes cached tokens; counting both would bill the cache twice.
            Assert.That(response.Usage, Is.EqualTo(new TokenUsage(176, 30, 1024, 0)));
            Assert.That(response.StopReason, Is.EqualTo(StopReason.ToolUse));
            Assert.That(response.Model, Is.EqualTo("gpt-6-luna-2026-10-01"));
            Assert.That(response.ToolCalls.Single().Id, Is.EqualTo("call_1"));
        });
    }
}

public class RoutingTests
{
    private static readonly ModelRoute Route = new() { Alias = "npc-dialogue", Model = "claude-haiku-5-5", Effort = ReasoningEffort.Low };

    private static ChatRequest Request(string model) => new(model, "s", [ChatMessage.User("hi")], [], 10, ReasoningEffort.High);

    [Test]
    public async Task Resolves_an_alias_and_applies_the_route_effort()
    {
        var anthropic = new ScriptedLlmClient(Responses.Text("ok"));
        var router = new RoutingLlmClient(new Dictionary<string, ILlmClient> { ["anthropic"] = anthropic }, [Route], allowConcreteModels: false);

        await router.CompleteAsync(Request("npc-dialogue"));

        Assert.That(anthropic.Requests.Single().Model, Is.EqualTo("claude-haiku-5-5"));
        Assert.That(anthropic.Requests.Single().Effort, Is.EqualTo(ReasoningEffort.Low));
    }

    [Test]
    public void The_gateway_refuses_models_it_has_no_route_for()
    {
        var router = new RoutingLlmClient(new Dictionary<string, ILlmClient> { ["anthropic"] = new ScriptedLlmClient(Responses.Text("ok")) }, [Route], allowConcreteModels: false);

        Assert.That(() => router.CompleteAsync(Request("claude-opus-5-5")), Throws.TypeOf<LlmException>().With.Message.Contains("Unknown route"));
    }

    [Test]
    public void A_provider_without_a_key_is_reported_on_use()
    {
        var router = new RoutingLlmClient(new Dictionary<string, ILlmClient>(), [], allowConcreteModels: true);

        Assert.That(() => router.CompleteAsync(Request("gpt-6-luna")), Throws.TypeOf<LlmException>().With.Message.Contains("not configured"));
    }
}
