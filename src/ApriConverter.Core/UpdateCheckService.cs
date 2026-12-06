using System.Net;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed record UpdateCheckResult(bool IsUpdateAvailable, string CurrentVersion, string LatestVersion, string ReleaseUrl);

/// <summary>Read-only GitHub Releases checker; never downloads or executes binaries automatically.</summary>
public static class UpdateCheckService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/Aprilarius/ApriConverter/releases/latest";
    private const string FallbackReleaseUrl = "https://github.com/Aprilarius/ApriConverter/releases/latest";

    public static bool IsSafeReleaseUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith("/Aprilarius/ApriConverter/", StringComparison.OrdinalIgnoreCase);

    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken token = default)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ApriConverter/{currentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(LatestReleaseApi, token).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Превышено время ожидания ответа GitHub.");
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException("GitHub временно ограничил число запросов. Повторите позже.");
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);

            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
            var rawUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;
            var safeUrl = IsSafeReleaseUrl(rawUrl) ? rawUrl! : FallbackReleaseUrl;
            var latestClean = tag.Trim().TrimStart('v', 'V').Split('+')[0].Split('-')[0];
            var currentClean = currentVersion.Trim().TrimStart('v', 'V').Split('+')[0].Split('-')[0];

            var isNewer = Version.TryParse(latestClean, out var latestVer)
                && Version.TryParse(currentClean, out var currentVer)
                && latestVer > currentVer;

            return new UpdateCheckResult(isNewer, currentClean, string.IsNullOrWhiteSpace(latestClean) ? currentClean : latestClean, safeUrl);
        }
    }
}
