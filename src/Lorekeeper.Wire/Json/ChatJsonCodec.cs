using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lorekeeper.Core.Llm;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Wire.Json
{
    /// <summary>
    /// The gateway contract: provider-neutral chat requests/responses as JSON.
    /// One codec serves both ends (the Unity client and the gateway), so they cannot drift apart.
    /// Field names are snake_case and explicit; nothing relies on reflection, which keeps IL2CPP stripping safe.
    /// </summary>
    public static class ChatJsonCodec
    {
        public static JObject EncodeRequest(ChatRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return new JObject
            {
                ["model"] = request.Model,
                ["system"] = request.SystemPrompt,
                ["max_output_tokens"] = request.MaxOutputTokens,
                ["effort"] = Snake(request.Effort),
                ["cache_policy"] = Snake(request.CachePolicy),
                ["tool_choice"] = Snake(request.ToolChoice),
                ["tools"] = EncodeTools(request.Tools),
                ["messages"] = new JArray(request.Messages.Select(EncodeMessage)),
            };
        }

        /// <summary>
        /// Tool definitions in their wire form. Two tool lists are the same tools exactly when they encode to the
        /// same JSON, so the gateway compares a request's tools with the game's in this form.
        /// </summary>
        public static JArray EncodeTools(IEnumerable<ToolSpec> tools)
        {
            if (tools == null)
            {
                throw new ArgumentNullException(nameof(tools));
            }

            return new JArray(tools.Select(EncodeTool));
        }

        public static ChatRequest DecodeRequest(JObject json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            return new ChatRequest(
                Required<string>(json, "model"),
                Required<string>(json, "system"),
                RequiredArray(json, "messages").Select(m => DecodeMessage((JObject)m)).ToList(),
                RequiredArray(json, "tools").Select(t => DecodeTool((JObject)t)).ToList(),
                Required<int>(json, "max_output_tokens"),
                ParseEnum<ReasoningEffort>(Required<string>(json, "effort")),
                ParseEnum<CachePolicy>(Required<string>(json, "cache_policy")),
                ParseEnum<ToolChoice>(Required<string>(json, "tool_choice")));
        }

        public static JObject EncodeResponse(ChatResponse response)
        {
            if (response == null)
            {
                throw new ArgumentNullException(nameof(response));
            }

            return new JObject
            {
                ["model"] = response.Model,
                ["stop_reason"] = Snake(response.StopReason),
                ["latency_ms"] = (long)response.Latency.TotalMilliseconds,
                ["usage"] = new JObject
                {
                    ["input_tokens"] = response.Usage.InputTokens,
                    ["output_tokens"] = response.Usage.OutputTokens,
                    ["cache_read_tokens"] = response.Usage.CacheReadTokens,
                    ["cache_write_tokens"] = response.Usage.CacheWriteTokens,
                },
                ["content"] = new JArray(response.Content.Select(EncodeBlock)),
            };
        }

        public static ChatResponse DecodeResponse(JObject json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            var usage = (JObject?)json["usage"] ?? throw new FormatException("Missing 'usage'.");
            return new ChatResponse(
                RequiredArray(json, "content").Select(b => DecodeBlock((JObject)b)).ToList(),
                ParseEnum<StopReason>(Required<string>(json, "stop_reason")),
                new TokenUsage(
                    Required<long>(usage, "input_tokens"),
                    Required<long>(usage, "output_tokens"),
                    Required<long>(usage, "cache_read_tokens"),
                    Required<long>(usage, "cache_write_tokens")),
                Required<string>(json, "model"),
                TimeSpan.FromMilliseconds(Required<long>(json, "latency_ms")));
        }

        internal static string Snake<TEnum>(TEnum value)
            where TEnum : struct, Enum
        {
            var name = value.ToString();
            var chars = new List<char>(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                if (char.IsUpper(name[i]) && i > 0)
                {
                    chars.Add('_');
                }

                chars.Add(char.ToLowerInvariant(name[i]));
            }

            return new string(chars.ToArray());
        }

        internal static TEnum ParseEnum<TEnum>(string snake)
            where TEnum : struct, Enum
        {
            var pascal = string.Concat(snake.Split('_').Select(part =>
                part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part.Substring(1)));
            return Enum.TryParse<TEnum>(pascal, ignoreCase: false, out var value) && Enum.IsDefined(typeof(TEnum), value)
                ? value
                : throw new FormatException($"Unknown {typeof(TEnum).Name} '{snake}'.");
        }

        private static JObject EncodeTool(ToolSpec tool) => new JObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["parameters"] = new JArray(tool.Parameters.Select(p => new JObject
            {
                ["name"] = p.Name,
                ["type"] = Snake(p.Type),
                ["description"] = p.Description,
                ["required"] = p.Required,
                ["enum"] = new JArray(p.AllowedValues),
            })),
        };

        private static ToolSpec DecodeTool(JObject json) => new ToolSpec(
            Required<string>(json, "name"),
            Required<string>(json, "description"),
            RequiredArray(json, "parameters").Select(p => new ToolParameter(
                Required<string>((JObject)p, "name"),
                ParseEnum<ParameterType>(Required<string>((JObject)p, "type")),
                Required<string>((JObject)p, "description"),
                Required<bool>((JObject)p, "required"),
                RequiredArray((JObject)p, "enum").Select(v => v.Value<string>()!).ToList())).ToList());

        private static JObject EncodeMessage(ChatMessage message) => new JObject
        {
            ["role"] = Snake(message.Role),
            ["content"] = new JArray(message.Content.Select(EncodeBlock)),
        };

        private static ChatMessage DecodeMessage(JObject json) => new ChatMessage(
            ParseEnum<ChatRole>(Required<string>(json, "role")),
            RequiredArray(json, "content").Select(b => DecodeBlock((JObject)b)).ToList());

        private static JObject EncodeBlock(ContentBlock block)
        {
            switch (block)
            {
                case TextBlock text:
                    return new JObject { ["type"] = "text", ["text"] = text.Text };
                case ToolCallBlock call:
                    return new JObject
                    {
                        ["type"] = "tool_call",
                        ["id"] = call.Id,
                        ["name"] = call.Name,
                        ["arguments"] = ToolArgumentsJson.ToJson(call.Arguments),
                    };
                case ToolResultBlock result:
                    return new JObject
                    {
                        ["type"] = "tool_result",
                        ["tool_call_id"] = result.ToolCallId,
                        ["content"] = result.Content,
                        ["is_error"] = result.IsError,
                    };
                case OpaqueBlock opaque:
                    var fields = new JObject();
                    foreach (var pair in opaque.Fields.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        fields[pair.Key] = pair.Value;
                    }

                    return new JObject
                    {
                        ["type"] = "opaque",
                        ["provider"] = opaque.Provider,
                        ["block_type"] = opaque.Type,
                        ["fields"] = fields,
                    };
                default:
                    throw new NotSupportedException($"Unknown content block {block.GetType().Name}.");
            }
        }

        private static ContentBlock DecodeBlock(JObject json)
        {
            var type = Required<string>(json, "type");
            switch (type)
            {
                case "text":
                    return new TextBlock(Required<string>(json, "text"));
                case "tool_call":
                    return new ToolCallBlock(
                        Required<string>(json, "id"),
                        Required<string>(json, "name"),
                        ToolArgumentsJson.FromJson((JObject?)json["arguments"] ?? new JObject()));
                case "tool_result":
                    return new ToolResultBlock(
                        Required<string>(json, "tool_call_id"),
                        Required<string>(json, "content"),
                        Required<bool>(json, "is_error"));
                case "opaque":
                    var fields = ((JObject?)json["fields"] ?? new JObject())
                        .Properties()
                        .ToDictionary(p => p.Name, p => p.Value.Value<string>() ?? string.Empty, StringComparer.Ordinal);
                    return new OpaqueBlock(Required<string>(json, "provider"), Required<string>(json, "block_type"), fields);
                default:
                    throw new FormatException($"Unknown content block type '{type}'.");
            }
        }

        private static T Required<T>(JObject json, string name)
        {
            var token = json[name];
            if (token == null || token.Type == JTokenType.Null)
            {
                throw new FormatException($"Missing '{name}'.");
            }

            return token.ToObject<T>() ?? throw new FormatException(string.Format(CultureInfo.InvariantCulture, "Bad '{0}'.", name));
        }

        private static JArray RequiredArray(JObject json, string name) =>
            json[name] as JArray ?? throw new FormatException($"Missing array '{name}'.");
    }
}
