using AIUpdater.Models;
using AIUpdater.Services;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckGitHubFallback(UpdateStage stage, IChangelogFormatParser[] parsers, string directory)
    {
        const string feed = """
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry><id>repo/1/process-daemon-v0.6.0</id><title>v9.0.0</title></entry>
              <entry><id>repo/1/rust-v3.0.0</id><title>Other application</title></entry>
              <entry><id>repo/1/v2.4.0</id><title>OpenCode v2.4.0</title></entry>
              <entry><id>repo/1/v1.9.9-beta.1</id><title>Preview</title></entry>
            </feed>
            """;
        var source = stage.GetChangelogSource();
        var atomUrl = source.PageUrl + ".atom";
        foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
        {
            using var handler = new ChangelogResponses(status, atomUrl, feed);
            using var client = new HttpClient(handler);
            var fetcher = new ChangelogContentFetcher(client);
            var repository = new FileChangelogRepository(Path.Combine(directory, status.ToString()));
            var service = new ChangelogService(fetcher, parsers, repository, new AgentChangelogTranslator());
            var (content, etag, notModified) = fetcher.FetchWithETagAsync(source, "\"original\"", default).GetAwaiter().GetResult();
            var releases = service.ParseReleases(content, source.Format);
            Check(etag is null && !notModified && releases.Select(item => item.Version).SequenceEqual(["2.4.0", "1.9.9-beta.1"]),
                "GitHub fallback did not preserve the OpenCode tag filter");
            Check(handler.Requests.SequenceEqual([source.DownloadUrl, atomUrl]) && handler.ReceivedTag == "\"original\"",
                "The GitHub API and the Atom feed must use separate validators");
            var document = new ChangelogDocument
            {
                SchemaVersion = ChangelogDocument.CurrentSchemaVersion, StageId = stage.Id,
                UpdatedAt = DateTimeOffset.UtcNow.AddDays(-1), ETag = "\"expired\"", Releases = releases,
            };
            service.SaveCachedDocument(document);
            var (fresh, cached) = service.LoadDocumentAsync(stage, true, default).GetAwaiter().GetResult();
            Check(!cached && fresh.ETag is null && handler.Requests.Count == 3 && handler.Requests.Last() == atomUrl,
                "GitHub retry window was ignored or the Atom result kept an old API validator");
            handler.AtomContent = "<feed>";
            var (previous, stale) = service.LoadDocumentAsync(stage, true, default).GetAwaiter().GetResult();
            Check(stale && previous.UpdatedAt == fresh.UpdatedAt && previous.Releases.Count == fresh.Releases.Count,
                "A broken Atom feed replaced the previous changelog");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                fetcher.FetchAsync(source, cancelled.Token).GetAwaiter().GetResult();
                throw new InvalidOperationException("Fallback ignored cancellation");
            }
            catch (OperationCanceledException) { }
        }
        using var plain = new ChangelogResponses(HttpStatusCode.Forbidden, atomUrl, feed) { AdvertiseRetry = false };
        using var plainClient = new HttpClient(plain);
        var ordinary = new ChangelogContentFetcher(plainClient);
        ordinary.FetchAsync(source, default).GetAwaiter().GetResult();
        ordinary.FetchAsync(source, default).GetAwaiter().GetResult();
        Check(plain.Requests.Count == 4, "A plain 403 was misclassified as exhausted quota");
    }

    private sealed class ChangelogResponses(HttpStatusCode status, string atomUrl, string feed) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public string? UserAgent { get; private set; }
        public string? ReceivedTag { get; private set; }
        public string AtomContent { get; set; } = feed;
        public bool AdvertiseRetry { get; init; } = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request.RequestUri!.AbsoluteUri);
            UserAgent = request.Headers.UserAgent.ToString();
            if (request.RequestUri.AbsoluteUri == atomUrl)
            {
                Check(!request.Headers.IfNoneMatch.Any(), "API ETag was forwarded to Atom");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AtomContent) });
            }
            ReceivedTag = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
            var response = new HttpResponseMessage(status);
            if (AdvertiseRetry && status == HttpStatusCode.TooManyRequests)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            }
            else if (AdvertiseRetry)
            {
                response.Headers.Add("X-RateLimit-Remaining", "0");
                response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString());
            }
            return Task.FromResult(response);
        }
    }
}
