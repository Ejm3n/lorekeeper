using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lorekeeper.Core.Llm;
using Lorekeeper.Wire.Http;
using UnityEngine.Networking;

namespace Lorekeeper.Client
{
    /// <summary>
    /// <see cref="IHttpTransport"/> over UnityWebRequest, which works on every player platform, WebGL included.
    /// Call it from the main thread. Core and Wire never use <c>ConfigureAwait(false)</c>, so their awaits come
    /// back to Unity's synchronization context and the request is always created there.
    /// </summary>
    public sealed class UnityWebRequestTransport : IHttpTransport
    {
        private readonly int _timeoutSeconds;

        public UnityWebRequestTransport(int timeoutSeconds)
        {
            _timeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
        }

        public async Task<HttpResult> PostJsonAsync(Uri url, string json, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = _timeoutSeconds,
            };
            request.SetRequestHeader("Content-Type", "application/json");
            foreach (var header in headers)
            {
                request.SetRequestHeader(header.Key, header.Value);
            }

            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellationToken.Register(() =>
            {
                request.Abort();
                done.TrySetCanceled(cancellationToken);
            }))
            {
                request.SendWebRequest().completed += _ => done.TrySetResult(true);
                await done.Task;
            }

            switch (request.result)
            {
                case UnityWebRequest.Result.Success:
                case UnityWebRequest.Result.ProtocolError:
                    // HTTP error statuses are returned, not thrown: GatewayLlmClient maps them to typed errors.
                    return new HttpResult((int)request.responseCode, request.downloadHandler.text, RetryAfter(request));
                default:
                    throw new LlmException("Gateway unreachable: " + request.error, isTransient: true);
            }
        }

        private static TimeSpan? RetryAfter(UnityWebRequest request)
        {
            var value = request.GetResponseHeader("Retry-After");
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0
                ? TimeSpan.FromSeconds(seconds)
                : (TimeSpan?)null;
        }
    }
}
