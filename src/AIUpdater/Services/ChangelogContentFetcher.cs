using AIUpdater.Bootstrap;
using AIUpdater.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace AIUpdater.Services;

public sealed class ChangelogContentFetcher : IChangelogContentFetcher
{
    private const long MaxResponseBufferBytes = 32L * 1024 * 1024;
    private static readonly HttpClient SharedClient = CreateClient();
    private readonly HttpClient _client;
    private readonly ILogger _logger;
    private long _gitHubRetryTicks;

    public ChangelogContentFetcher(HttpClient? client = null, ILogger<ChangelogContentFetcher>? logger = null)
    {
        _client = client ?? SharedClient;
        _logger = logger ?? NullLogger<ChangelogContentFetcher>.Instance;
    }

    public async Task<string> FetchAsync(ChangelogSource source, CancellationToken cancellationToken)
    {
        var (content, _, _) = await FetchWithETagAsync(source, null, cancellationToken);
        return content;
    }

    public async Task<(string Content, string? ETag, bool NotModified)> FetchWithETagAsync(
        ChangelogSource source,
        string? cachedETag,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(source.Format, "agy", StringComparison.OrdinalIgnoreCase)
            || string.Equals(source.DownloadUrl, "local://agy-changelog", StringComparison.OrdinalIgnoreCase))
        {
            return (await LoadAgyChangelogAsync(cancellationToken), null, false);
        }

        if (source.DownloadUrl is null || source.DownloadUrl.StartsWith("local://", StringComparison.OrdinalIgnoreCase))
        {
            return ("", null, false);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, source.DownloadUrl);
        var atomUrl = source.PageUrl is not null && source.Format is "github" or "github-releases" or "antigravity-cli" or "opencode-releases"
            ? source.PageUrl.TrimEnd('/') + ".atom"
            : null;
        if (atomUrl is not null && GitHubApiPaused(request.RequestUri))
        {
            return (await DownloadUrlAsync(atomUrl, cancellationToken), null, false);
        }
        if (!string.IsNullOrWhiteSpace(cachedETag) && EntityTagHeaderValue.TryParse(cachedETag, out var etagValue))
        {
            request.Headers.IfNoneMatch.Add(etagValue);
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            using var response = await _client.SendAsync(request, cancellationToken);
            RecordGitHubRetry(request.RequestUri, response);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                _logger.ChangelogHttpNotModified(source.DownloadUrl);
                return ("", cachedETag, true);
            }

            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var etag = response.Headers.ETag?.ToString();
            _logger.ChangelogHttpFetched(source.DownloadUrl, content.Length, etag is not null, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return (content, etag, false);
        }
        catch (HttpRequestException exception) when (atomUrl is not null && !cancellationToken.IsCancellationRequested)
        {
            _logger.ChangelogHttpFallbackToAtom(exception, source.DownloadUrl, atomUrl);
            var atomContent = await DownloadUrlAsync(atomUrl, cancellationToken);
            return (atomContent, null, false);
        }
    }

    public async Task<string> DownloadUrlAsync(string url, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (GitHubApiPaused(request.RequestUri))
        {
            throw new HttpRequestException("GitHub временно ограничил запросы. Повторите попытку позднее.");
        }
        using var response = await _client.SendAsync(request, cancellationToken);
        RecordGitHubRetry(request.RequestUri, response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private bool GitHubApiPaused(Uri? uri) =>
        uri?.Host == "api.github.com" && Interlocked.Read(ref _gitHubRetryTicks) > DateTimeOffset.UtcNow.UtcTicks;

    private void RecordGitHubRetry(Uri? uri, HttpResponseMessage response)
    {
        if (uri?.Host != "api.github.com" || response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
        {
            return;
        }

        var headers = response.Headers;
        var now = DateTimeOffset.UtcNow;
        var until = headers.RetryAfter?.Date;
        if (headers.RetryAfter?.Delta is { } delay && delay <= DateTimeOffset.MaxValue - now)
        {
            until = now + delay;
        }
        if (headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0"
            && headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out var seconds)
            && seconds > now.ToUnixTimeSeconds() && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            var resetAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (until is null || resetAt > until)
            {
                until = resetAt;
            }
        }
        if (until is { } retry && retry > now)
        {
            long previous;
            do
            {
                previous = Interlocked.Read(ref _gitHubRetryTicks);
                if (previous >= retry.UtcTicks) return;
            }
            while (Interlocked.CompareExchange(ref _gitHubRetryTicks, retry.UtcTicks, previous) != previous);
            _logger.GitHubRetryScheduled((int)response.StatusCode, retry);
        }
    }

    public string? FindAgyExecutable()
    {
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Where(directory => !string.IsNullOrWhiteSpace(directory))
            .Select(directory => Path.Combine(directory.Trim('"'), "agy.exe"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe"));

        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<string> RunCommandAsync(
        string executable,
        IReadOnlyList<string> arguments,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
        };

        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        var startedAt = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), output, error);
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException($"{Path.GetFileNameWithoutExtension(executable)}: {await error}");
            }

            var trimmed = (await output).Trim();
            _logger.ExternalCommandCompleted(Path.GetFileName(executable), arguments.Count, trimmed.Length, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return trimmed;
        }
        catch (OperationCanceledException)
        {
            _logger.ExternalCommandTimedOutOrCancelled(Path.GetFileName(executable), timeoutSeconds);
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
            }

            throw;
        }
        catch (Win32Exception exception)
        {
            throw new InvalidDataException($"Не удалось запустить {executable}.", exception);
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(CreateHandler()) { Timeout = TimeSpan.FromSeconds(25) };
        ConfigureClient(client);
        return client;
    }

    internal static HttpMessageHandler CreateHandler() =>
        new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };

    internal static void ConfigureClient(HttpClient client)
    {
        client.MaxResponseContentBufferSize = MaxResponseBufferBytes;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AIUpdater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, text/html, application/xhtml+xml, application/xml;q=0.9, */*;q=0.8");
    }

    private async Task<string> LoadAgyChangelogAsync(CancellationToken cancellationToken)
    {
        var executable = FindAgyExecutable() ?? throw new InvalidDataException("agy не установлен или не найден.");
        var text = await RunCommandAsync(executable, ["changelog"], 20, cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException("agy не вернул историю изменений.");
        }

        if (text.Length > 40000)
        {
            var end = text.LastIndexOf('\n', 40000);
            text = text[..(end > 0 ? end : 40000)] + "\n\nПолная история доступна по кнопке «Открыть источник».";
        }

        return text.Trim();
    }
}
