using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace QuickCode.Demo.Gateway.Helpers;

/// <summary>
/// Fetches and caches GCP Cloud Run OIDC ID tokens from the metadata server so Gateway can call
/// private (--no-allow-unauthenticated) backend Cloud Run services via X-Serverless-Authorization
/// without colliding with the QuickCode RS256 Bearer token in Authorization.
/// Complete no-op outside Cloud Run (when K_SERVICE is unset) or for non-.run.app URLs.
/// </summary>
public static class CloudRunIdTokenProvider
{
    private const string MetadataEndpoint =
        "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/identity?audience=";

    private static readonly bool IsCloudRun =
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("K_SERVICE"));

    private static readonly HttpClient MetadataClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private static readonly ConcurrentDictionary<string, CachedToken> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan TokenTtl = TimeSpan.FromMinutes(45);

    private sealed record CachedToken(string Token, DateTimeOffset ExpiresAtUtc);

    public static bool ShouldAttachToken(Uri? destinationUri)
    {
        return IsCloudRun
            && destinationUri != null
            && destinationUri.IsAbsoluteUri
            && string.Equals(destinationUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && destinationUri.Host.EndsWith(".run.app", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<string?> GetIdTokenAsync(Uri? destinationUri, CancellationToken cancellationToken = default)
    {
        if (!ShouldAttachToken(destinationUri))
            return null;

        var audience = $"{destinationUri!.Scheme}://{destinationUri.Host}";
        var now = DateTimeOffset.UtcNow;

        if (Cache.TryGetValue(audience, out var cached) && cached.ExpiresAtUtc > now)
            return cached.Token;

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                MetadataEndpoint + Uri.EscapeDataString(audience));
            request.Headers.TryAddWithoutValidation("Metadata-Flavor", "Google");

            using var response = await MetadataClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warning("CloudRunIdTokenProvider: metadata server returned {StatusCode} for {Audience}",
                    (int)response.StatusCode, audience);
                return null;
            }

            var token = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
            if (string.IsNullOrWhiteSpace(token))
                return null;

            Cache[audience] = new CachedToken(token, now.Add(TokenTtl));
            return token;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "CloudRunIdTokenProvider: failed to fetch OIDC ID token for {Audience}", audience);
            return null;
        }
    }

    public static async Task ApplyHeaderAsync(HttpRequestHeaders headers, Uri? destinationUri, CancellationToken cancellationToken = default)
    {
        var token = await GetIdTokenAsync(destinationUri, cancellationToken);
        if (string.IsNullOrWhiteSpace(token))
            return;

        headers.Remove("X-Serverless-Authorization");
        headers.TryAddWithoutValidation("X-Serverless-Authorization", $"Bearer {token}");
    }

    public static HttpClient CreateHttpClient()
    {
        return new HttpClient(new CloudRunAuthHttpClientHandler());
    }
}

public sealed class CloudRunAuthDelegatingHandler : DelegatingHandler
{
    public CloudRunAuthDelegatingHandler()
    {
    }

    public CloudRunAuthDelegatingHandler(HttpMessageHandler innerHandler) : base(innerHandler)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await CloudRunIdTokenProvider.ApplyHeaderAsync(request.Headers, request.RequestUri, cancellationToken);
        return await base.SendAsync(request, cancellationToken);
    }
}

public sealed class CloudRunAuthHttpClientHandler : HttpClientHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await CloudRunIdTokenProvider.ApplyHeaderAsync(request.Headers, request.RequestUri, cancellationToken);
        return await base.SendAsync(request, cancellationToken);
    }
}

