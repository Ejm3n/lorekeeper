using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;
using Lorekeeper.Wire.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Wire.Http
{
    /// <summary>Paths, headers and error codes shared by the gateway and its clients.</summary>
    public static class GatewayProtocol
    {
        public const string ChatPath = "v1/chat";
        public const string SessionHeader = "X-Lorekeeper-Session";

        public const string BudgetExceeded = "budget_exceeded";
        public const string RateLimited = "rate_limited";
        public const string Upstream = "upstream_error";
        public const string BadRequest = "bad_request";

        public static string ErrorBody(string type, string message) =>
            new JObject { ["error"] = new JObject { ["type"] = type, ["message"] = message } }.ToString(Formatting.None);
    }

    /// <summary>
    /// The game's <see cref="ILlmClient"/>: posts the provider-neutral request to our gateway.
    /// The client never sees a vendor key or a vendor SDK; the gateway decides which model serves the alias.
    /// </summary>
    public sealed class GatewayLlmClient : ILlmClient
    {
        private readonly IHttpTransport _transport;
        private readonly Uri _chatUrl;
        private readonly Dictionary<string, string> _headers;

        public GatewayLlmClient(IHttpTransport transport, Uri gatewayBaseUrl, string sessionId)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            if (gatewayBaseUrl == null)
            {
                throw new ArgumentNullException(nameof(gatewayBaseUrl));
            }

            _chatUrl = new Uri(gatewayBaseUrl, GatewayProtocol.ChatPath);
            _headers = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [GatewayProtocol.SessionHeader] = string.IsNullOrEmpty(sessionId) ? throw new ArgumentException("Session id is required.", nameof(sessionId)) : sessionId,
            };
        }

        public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            var body = ChatJsonCodec.EncodeRequest(request).ToString(Formatting.None);
            var result = await _transport.PostJsonAsync(_chatUrl, body, _headers, cancellationToken);
            if (result.StatusCode == 200)
            {
                return ChatJsonCodec.DecodeResponse(JObject.Parse(result.Body));
            }

            throw ToException(result);
        }

        internal static LlmException ToException(HttpResult result)
        {
            string type = string.Empty, message = result.Body;
            try
            {
                var error = JObject.Parse(result.Body)["error"];
                type = error?.Value<string>("type") ?? string.Empty;
                message = error?.Value<string>("message") ?? result.Body;
            }
            catch (JsonReaderException)
            {
                // Not our error format (proxy page, empty body): keep the raw text.
            }

            if (type == GatewayProtocol.BudgetExceeded)
            {
                return new BudgetExceededException(message);
            }

            var transient = result.StatusCode == 429 || result.StatusCode == 408 || result.StatusCode >= 500;
            return new LlmException($"Gateway {result.StatusCode} {type}: {message}", transient, result.RetryAfter);
        }
    }
}
