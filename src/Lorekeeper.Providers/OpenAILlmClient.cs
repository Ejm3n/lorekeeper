using System.ClientModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using OpenAI;
using OpenAI.Chat;
using Llm = Lorekeeper.Core.Llm;

namespace Lorekeeper.Providers;

/// <summary>
/// <see cref="Llm.ILlmClient"/> over the official OpenAI .NET SDK, Chat Completions API.
/// Chat Completions fits a client-owned history: the request is stateless, and the server-side
/// conversation state the Responses API offers is not needed when the game keeps the history.
/// </summary>
public sealed class OpenAILlmClient : Llm.ILlmClient
{
    private readonly OpenAIClient _client;
    private readonly ConcurrentDictionary<string, ChatClient> _chatClients = new(StringComparer.Ordinal);

    public OpenAILlmClient(OpenAIClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<Llm.ChatResponse> CompleteAsync(Llm.ChatRequest request, CancellationToken cancellationToken = default)
    {
        var chat = _chatClients.GetOrAdd(request.Model, _client.GetChatClient);
        var clock = Stopwatch.StartNew();
        try
        {
            var result = await chat.CompleteChatAsync(OpenAIMapper.ToMessages(request), OpenAIMapper.ToOptions(request), cancellationToken);
            return OpenAIMapper.FromCompletion(result.Value, clock.Elapsed);
        }
        catch (ClientResultException ex)
        {
            var transient = ex.Status is 408 or 429 or >= 500;
            throw new Llm.LlmException($"OpenAI {ex.Status}: {ex.Message}", transient, innerException: ex);
        }
    }
}

internal static class OpenAIMapper
{
    /// <summary>OpenAI has no is_error flag on tool results, so the error is stated in the content.</summary>
    internal const string ToolErrorPrefix = "ERROR: ";

    public static List<ChatMessage> ToMessages(Llm.ChatRequest request)
    {
        var messages = new List<ChatMessage> { new SystemChatMessage(request.SystemPrompt) };
        foreach (var message in request.Messages)
        {
            if (message.Role == Llm.ChatRole.Assistant)
            {
                messages.Add(ToAssistant(message));
                continue;
            }

            // Tool results must directly follow the assistant message that asked for them.
            foreach (var result in message.Content.OfType<Llm.ToolResultBlock>())
            {
                messages.Add(new ToolChatMessage(result.ToolCallId, result.IsError ? ToolErrorPrefix + result.Content : result.Content));
            }

            var text = string.Join("\n", message.Content.OfType<Llm.TextBlock>().Select(t => t.Text));
            if (text.Length > 0)
            {
                messages.Add(new UserChatMessage(text));
            }
        }

        return messages;
    }

    public static ChatCompletionOptions ToOptions(Llm.ChatRequest request)
    {
        var options = new ChatCompletionOptions { MaxOutputTokenCount = request.MaxOutputTokens };
        foreach (var tool in request.Tools)
        {
            options.Tools.Add(ChatTool.CreateFunctionTool(tool.Name, tool.Description, BinaryData.FromString(JsonValues.SchemaJson(tool))));
        }

        if (request.Tools.Count > 0)
        {
            options.ToolChoice = request.ToolChoice == Llm.ToolChoice.None ? ChatToolChoice.CreateNoneChoice() : ChatToolChoice.CreateAutoChoice();
        }

        // The SDK marks reasoning effort as evaluation-only (OPENAI001). It is the documented knob for
        // reasoning models, so we use it and keep it in this one spot in case the SDK renames it.
#pragma warning disable OPENAI001
        options.ReasoningEffortLevel = request.Effort switch
        {
            Llm.ReasoningEffort.Low => ChatReasoningEffortLevel.Low,
            Llm.ReasoningEffort.Medium => ChatReasoningEffortLevel.Medium,
            Llm.ReasoningEffort.High => ChatReasoningEffortLevel.High,
            _ => null,
        };
#pragma warning restore OPENAI001

        // Prompt caching is automatic on OpenAI (prefix match); the cache policy needs no flag here.
        return options;
    }

    public static Llm.ChatResponse FromCompletion(ChatCompletion completion, TimeSpan latency)
    {
        var blocks = new List<Llm.ContentBlock>();
        var text = string.Concat(completion.Content.Where(p => p.Kind == ChatMessageContentPartKind.Text).Select(p => p.Text));
        if (text.Length > 0)
        {
            blocks.Add(new Llm.TextBlock(text));
        }

        foreach (var call in completion.ToolCalls)
        {
            blocks.Add(new Llm.ToolCallBlock(call.Id, call.FunctionName, JsonValues.ParseArguments(call.FunctionArguments.ToString())));
        }

        var usage = completion.Usage;
        var cached = usage?.InputTokenDetails?.CachedTokenCount ?? 0;
        var stop = completion.Refusal != null ? Llm.StopReason.Refusal : completion.FinishReason switch
        {
            ChatFinishReason.Stop => Llm.StopReason.EndTurn,
            ChatFinishReason.ToolCalls => Llm.StopReason.ToolUse,
            ChatFinishReason.Length => Llm.StopReason.MaxTokens,
            ChatFinishReason.ContentFilter => Llm.StopReason.Refusal,
            _ => Llm.StopReason.Other,
        };

        return new Llm.ChatResponse(
            blocks,
            stop,
            new Llm.TokenUsage(
                inputTokens: (usage?.InputTokenCount ?? 0) - cached, // prompt_tokens includes cached_tokens
                outputTokens: usage?.OutputTokenCount ?? 0,           // completion_tokens includes reasoning tokens
                cacheReadTokens: cached),
            completion.Model,
            latency);
    }

    private static AssistantChatMessage ToAssistant(Llm.ChatMessage message)
    {
        var calls = message.Content.OfType<Llm.ToolCallBlock>()
            .Select(c => ChatToolCall.CreateFunctionToolCall(c.Id, c.Name, BinaryData.FromString(JsonValues.ToElementsJson(c.Arguments))))
            .ToList();
        var text = string.Join("\n", message.Content.OfType<Llm.TextBlock>().Select(t => t.Text));

        // Reasoning blocks from other vendors (OpaqueBlock) are dropped: they mean nothing to this API.
        var assistant = calls.Count > 0 ? new AssistantChatMessage(calls) : new AssistantChatMessage(text);
        if (calls.Count > 0 && text.Length > 0)
        {
            assistant.Content.Add(ChatMessageContentPart.CreateTextPart(text));
        }

        return assistant;
    }
}
