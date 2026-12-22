using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using EnterpriseAdmin.Api.Modules.Logging.Pipeline;
using Microsoft.Extensions.Http;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// DelegatingHandler automatically attached to every IHttpClientFactory client via
/// LoggingHttpMessageHandlerBuilderFilter. Captures target URL, status code, duration,
/// masked request headers, masked request/response body summaries, and propagates W3C traceparent.
/// </summary>
public sealed class OutboundHttpLoggingHandler(
    string clientName,
    ILogPublisher publisher,
    LogRuntimePolicyHolder policyHolder) : DelegatingHandler
{
    private static readonly string[] TextMediaPrefixes =
    [
        "application/json",
        "application/problem+json",
        "application/xml",
        "application/x-www-form-urlencoded",
        "text/"
    ];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // Propagate W3C traceparent header when Activity is present
        if (Activity.Current is { } activity && !request.Headers.Contains("traceparent"))
        {
            request.Headers.TryAddWithoutValidation("traceparent", activity.Id);
        }

        var policy = policyHolder.Current;
        if (!policy.OutboundHttpLogEnabled)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var maxBody = Math.Clamp(policy.OutboundHttpBodyMaxLength, 256, 8192);
        var reqHeadersSummary = BuildMaskedHeadersSummary(request);
        var reqBodySummary = await ReadMaskedContentAsync(request.Content, maxBody, cancellationToken);

        var uri = request.RequestUri;
        var targetUrl = uri?.ToString() ?? string.Empty;
        var targetHost = uri?.Host ?? "unknown";

        var sw = Stopwatch.StartNew();
        HttpResponseMessage? response = null;
        Exception? failure = null;

        try
        {
            response = await base.SendAsync(request, cancellationToken);
            return response;
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            sw.Stop();
            string? respBodySummary = null;
            if (response?.Content is not null)
            {
                try
                {
                    respBodySummary = await ReadMaskedContentAsync(response.Content, maxBody, cancellationToken);
                }
                catch
                {
                    // Never interfere with caller reading the response
                }
            }

            publisher.Publish(new OutboundHttpLogEvent
            {
                ClientName = string.IsNullOrWhiteSpace(clientName) ? "default" : clientName,
                HttpMethod = request.Method.Method,
                TargetUrl = targetUrl,
                TargetHost = targetHost,
                StatusCode = response is not null ? (int)response.StatusCode : null,
                IsSuccess = failure is null && response is { IsSuccessStatusCode: true },
                DurationMs = sw.ElapsedMilliseconds,
                RequestHeadersSummary = reqHeadersSummary,
                RequestBodySummary = reqBodySummary,
                ResponseBodySummary = respBodySummary,
                ErrorType = failure?.GetType().FullName,
                ErrorMessage = failure?.Message
            });
        }
    }

    private static string? BuildMaskedHeadersSummary(HttpRequestMessage request)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in request.Headers)
        {
            dict[h.Key] = SensitiveDataMasker.IsSensitiveKey(h.Key)
                ? SensitiveDataMasker.Placeholder
                : string.Join(", ", h.Value);
        }
        if (request.Content is not null)
        {
            foreach (var h in request.Content.Headers)
            {
                dict[h.Key] = SensitiveDataMasker.IsSensitiveKey(h.Key)
                    ? SensitiveDataMasker.Placeholder
                    : string.Join(", ", h.Value);
            }
        }
        if (dict.Count == 0) return null;
        return SensitiveDataMasker.MaskJsonOrText(JsonSerializer.Serialize(dict), 2000);
    }

    private static async Task<string?> ReadMaskedContentAsync(
        HttpContent? content,
        int maxLength,
        CancellationToken ct)
    {
        if (content is null) return null;

        var mediaType = content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrWhiteSpace(mediaType) && !IsTextMedia(mediaType))
        {
            var len = content.Headers.ContentLength;
            return len.HasValue ? $"[binary:{mediaType} {len.Value} bytes]" : $"[binary:{mediaType}]";
        }

        // Buffer content safely so downstream consumers can still read it
        await content.LoadIntoBufferAsync(ct);
        var rawBytes = await content.ReadAsByteArrayAsync(ct);
        if (rawBytes.Length == 0) return null;

        var text = Encoding.UTF8.GetString(rawBytes, 0, Math.Min(rawBytes.Length, maxLength * 2));
        return SensitiveDataMasker.MaskJsonOrText(text, maxLength);
    }

    private static bool IsTextMedia(string mediaType)
    {
        foreach (var prefix in TextMediaPrefixes)
        {
            if (mediaType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// Automatically attaches OutboundHttpLoggingHandler to every HttpClient built by IHttpClientFactory.
/// </summary>
public sealed class LoggingHttpMessageHandlerBuilderFilter(
    ILogPublisher publisher,
    LogRuntimePolicyHolder policyHolder) : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) =>
        builder =>
        {
            next(builder);
            builder.AdditionalHandlers.Add(
                new OutboundHttpLoggingHandler(builder.Name ?? "default", publisher, policyHolder));
        };
}
