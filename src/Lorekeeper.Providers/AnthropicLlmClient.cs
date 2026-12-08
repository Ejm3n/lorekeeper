using System.Diagnostics;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Llm = Lorekeeper.Core.Llm;

namespace Lorekeeper.Providers;

/// <summary>
/// <see cref="Llm.ILlmClient"/> over the official Anthropic C# SDK (Messages API).
/// The SDK retries 429/5xx itself, so this class only classifies what is left.
/// </summary>
public sealed class AnthropicLlmClient : Llm.ILlmClient
{
    private readonly AnthropicClient _client;

    public AnthropicLlmClient(AnthropicClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<Llm.ChatResponse> CompleteAsync(Llm.ChatRequest request, CancellationToken cancellationToken = default)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var message = await _client.Messages.Create(AnthropicMapper.ToParams(request), cancellationToken);
            return AnthropicMapper.FromMessage(message, clock.Elapsed);
        }
        catch (Exception ex) when (ex is AnthropicRateLimitException or AnthropicOverloadedException or Anthropic5xxException or AnthropicIOException)
        {
            throw new Llm.LlmException("Anthropic is unavailable: " + ex.Message, isTransient: true, innerException: ex);
        }
        catch (AnthropicApiException ex)
        {
            throw new Llm.LlmException("Anthropic rejected the request: " + ex.Message, isTransient: false, innerException: ex);
        }
    }
}

/// <summary>Pure mapping between Core types and SDK types; unit-tested without network.</summary>
internal static class AnthropicMapper
{
    public static MessageCreateParams ToParams(Llm.ChatRequest request)
    {
        var cacheSystem = request.CachePolicy != Llm.CachePolicy.None;
        var cacheHistory = request.CachePolicy == Llm.CachePolicy.StablePrefixAndHistory;

        var messages = new List<MessageParam>(request.Messages.Count);
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var isLast = i == request.Messages.Count - 1;
            messages.Add(ToMessageParam(request.Messages[i], cacheHistory && isLast));
        }

        // Render order is tools -> system -> messages. One breakpoint on the system block caches tools + system;
        // a second one on the newest message lets each turn read the previous turns from cache.
        var parameters = new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxOutputTokens,
            System = new List<TextBlockParam>
            {
                cacheSystem
                    ? new TextBlockParam { Text = request.SystemPrompt, CacheControl = new CacheControlEphemeral() }
                    : new TextBlockParam { Text = request.SystemPrompt },
            },
            Messages = messages,
            Tools = request.Tools.Select(ToTool).Select(t => (ToolUnion)t).ToList(),
            ToolChoice = request.ToolChoice == Llm.ToolChoice.None ? new ToolChoiceNone() : new ToolChoiceAuto(),
        };

        return request.Effort switch
        {
            Llm.ReasoningEffort.Low => parameters with { OutputConfig = new OutputConfig { Effort = Effort.Low } },
            Llm.ReasoningEffort.Medium => parameters with { OutputConfig = new OutputConfig { Effort = Effort.Medium } },
            Llm.ReasoningEffort.High => parameters with { OutputConfig = new OutputConfig { Effort = Effort.High } },
            _ => parameters,
        };
    }

    public static Llm.ChatResponse FromMessage(Message message, TimeSpan latency)
    {
        var blocks = new List<Llm.ContentBlock>();
        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var text))
            {
                blocks.Add(new Llm.TextBlock(text.Text));
            }
            else if (block.TryPickToolUse(out var toolUse))
            {
                blocks.Add(new Llm.ToolCallBlock(toolUse.ID, toolUse.Name, JsonValues.ToArguments(toolUse.Input)));
            }
            else if (block.TryPickThinking(out var thinking))
            {
                // Signed reasoning must be replayed unchanged in later requests to the same model.
                blocks.Add(new Llm.OpaqueBlock(ProviderNames.Anthropic, "thinking", new Dictionary<string, string>
                {
                    ["thinking"] = thinking.Thinking,
                    ["signature"] = thinking.Signature,
                }));
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                blocks.Add(new Llm.OpaqueBlock(ProviderNames.Anthropic, "redacted_thinking", new Dictionary<string, string>
                {
                    ["data"] = redacted.Data,
                }));
            }
        }

        var usage = message.Usage;
        return new Llm.ChatResponse(
            blocks,
            MapStopReason(message.StopReason?.ToString()),
            new Llm.TokenUsage(
                usage.InputTokens,
                usage.OutputTokens,
                usage.CacheReadInputTokens ?? 0,
                usage.CacheCreationInputTokens ?? 0),
            message.Model.ToString() ?? string.Empty,
            latency);
    }

    internal static Llm.StopReason MapStopReason(string? stopReason) => stopReason switch
    {
        "end_turn" or "stop_sequence" => Llm.StopReason.EndTurn,
        "tool_use" => Llm.StopReason.ToolUse,
        "max_tokens" or "model_context_window_exceeded" => Llm.StopReason.MaxTokens,
        "refusal" => Llm.StopReason.Refusal,
        _ => Llm.StopReason.Other,
    };

    private static Tool ToTool(Llm.ToolSpec spec) => new()
    {
        Name = spec.Name,
        Description = spec.Description,
        InputSchema = new InputSchema
        {
            Properties = JsonValues.SchemaProperties(spec),
            Required = JsonValues.RequiredNames(spec),
        },
    };

    private static MessageParam ToMessageParam(Llm.ChatMessage message, bool cacheBreakpoint)
    {
        var content = new List<ContentBlockParam>();
        var lastIndex = message.Content.Count - 1;
        for (var i = 0; i < message.Content.Count; i++)
        {
            var cache = cacheBreakpoint && i == lastIndex ? new CacheControlEphemeral() : null;
            switch (message.Content[i])
            {
                case Llm.TextBlock text:
                    content.Add(new TextBlockParam { Text = text.Text, CacheControl = cache });
                    break;
                case Llm.ToolCallBlock call:
                    content.Add(new ToolUseBlockParam { ID = call.Id, Name = call.Name, Input = JsonValues.ToElements(call.Arguments), CacheControl = cache });
                    break;
                case Llm.ToolResultBlock result:
                    content.Add(new ToolResultBlockParam { ToolUseID = result.ToolCallId, Content = result.Content, IsError = result.IsError, CacheControl = cache });
                    break;
                case Llm.OpaqueBlock { Provider: ProviderNames.Anthropic, Type: "thinking" } opaque:
                    content.Add(new ThinkingBlockParam { Thinking = opaque.Fields["thinking"], Signature = opaque.Fields["signature"] });
                    break;
                case Llm.OpaqueBlock { Provider: ProviderNames.Anthropic, Type: "redacted_thinking" } opaque:
                    content.Add(new RedactedThinkingBlockParam { Data = opaque.Fields["data"] });
                    break;
                case Llm.OpaqueBlock:
                    // Another vendor's reasoning: meaningless here, drop it.
                    break;
                default:
                    throw new NotSupportedException(message.Content[i].GetType().Name);
            }
        }

        return message.Role == Llm.ChatRole.User
            ? new UserMessageParam { Content = content }
            : new AssistantMessageParam { Content = content };
    }
}
