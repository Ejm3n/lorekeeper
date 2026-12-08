using System.Globalization;
using Lorekeeper.Core.Llm;
using Lorekeeper.Wire.Http;
using Lorekeeper.Wire.Json;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Lorekeeper.Gateway;

/// <summary>
/// POST /v1/chat: the provider-neutral request in, the provider-neutral response out (see <see cref="ChatJsonCodec"/>).
/// Status codes tell the client whether to retry, which <see cref="GatewayLlmClient"/> relies on:
/// 400 and 402 and 422 never, 429 and 503 after Retry-After.
/// </summary>
public static class ChatEndpoint
{
    public const string RateLimitPolicy = "per-session";

    public static IEndpointConventionBuilder MapChat(this IEndpointRouteBuilder app, GatewayOptions options) =>
        app.MapPost("/" + GatewayProtocol.ChatPath, HandleAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(options.MaxRequestBytes));

    private static async Task<IResult> HandleAsync(HttpContext http, MeteredChatService chat, CancellationToken cancellationToken)
    {
        var sessionId = http.Request.Headers[GatewayProtocol.SessionHeader].ToString();
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 128)
        {
            return Error(StatusCodes.Status400BadRequest, GatewayProtocol.BadRequest, $"Header {GatewayProtocol.SessionHeader} is required (1-128 chars).");
        }

        ChatRequest request;
        try
        {
            using var reader = new StreamReader(http.Request.Body);
            request = ChatJsonCodec.DecodeRequest(JObject.Parse(await reader.ReadToEndAsync(cancellationToken)));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException or InvalidCastException)
        {
            return Error(StatusCodes.Status400BadRequest, GatewayProtocol.BadRequest, "Malformed chat request: " + ex.Message);
        }

        try
        {
            var response = await chat.CompleteAsync(sessionId, request, cancellationToken);
            return Results.Text(ChatJsonCodec.EncodeResponse(response).ToString(Formatting.None), "application/json");
        }
        catch (GatewayRequestException ex)
        {
            return Error(StatusCodes.Status400BadRequest, GatewayProtocol.BadRequest, ex.Message);
        }
        catch (BudgetExceededException ex)
        {
            return Error(StatusCodes.Status402PaymentRequired, GatewayProtocol.BudgetExceeded, ex.Message);
        }
        catch (LlmException ex) when (ex.IsTransient)
        {
            if (ex.RetryAfter is { } retryAfter)
            {
                http.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            }

            return Error(StatusCodes.Status503ServiceUnavailable, GatewayProtocol.Upstream, ex.Message);
        }
        catch (LlmException ex)
        {
            // The provider rejected a well-formed request (bad tool schema, refused input): retrying will not help.
            return Error(StatusCodes.Status422UnprocessableEntity, GatewayProtocol.Upstream, ex.Message);
        }
    }

    internal static IResult Error(int status, string type, string message) =>
        Results.Text(GatewayProtocol.ErrorBody(type, message), "application/json", statusCode: status);
}
