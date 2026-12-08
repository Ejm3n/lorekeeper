using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Wire.Http
{
    public sealed class HttpResult
    {
        public HttpResult(int statusCode, string body, TimeSpan? retryAfter = null)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
            RetryAfter = retryAfter;
        }

        public int StatusCode { get; }

        public string Body { get; }

        public TimeSpan? RetryAfter { get; }
    }

    /// <summary>
    /// Minimal HTTP port. Unity implements it with UnityWebRequest (works on every platform, WebGL included),
    /// .NET with HttpClient. Network failures surface as a transient <see cref="LlmException"/>;
    /// HTTP error statuses are returned, not thrown.
    /// </summary>
    public interface IHttpTransport
    {
        Task<HttpResult> PostJsonAsync(Uri url, string json, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken);
    }

    public sealed class HttpClientTransport : IHttpTransport
    {
        private readonly HttpClient _http;

        public HttpClientTransport(HttpClient http)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
        }

        public async Task<HttpResult> PostJsonAsync(Uri url, string json, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            foreach (var header in headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            try
            {
                using var response = await _http.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsStringAsync();
                return new HttpResult((int)response.StatusCode, body, response.Headers.RetryAfter?.Delta);
            }
            catch (HttpRequestException ex)
            {
                throw new LlmException("Gateway unreachable: " + ex.Message, isTransient: true, innerException: ex);
            }
        }
    }
}
