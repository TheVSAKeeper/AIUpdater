using AIUpdater.Bootstrap;
using AIUpdater.ViewModels;
using AIUpdater.Views;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using KeepShell.ViewModels;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows.Controls;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckApplicationRelease(
        VisualTestHost host, MainWindow window, ShellViewModel shell, ReleaseResponses releases, ReleaseLinks links, string output)
    {
        foreach (var number in new[] { "1", "5.2", "65534.65534" })
            Check(ApplicationRelease.TryParseNumber(number, out _), $"Valid version {number} was rejected");
        foreach (var number in new[] { "0", "05", "1.0", "1.2.3", "65535", "1.65535", "6-preview", "2/other", "v4" })
            Check(!ApplicationRelease.TryParseNumber(number, out _), $"Invalid version {number} was accepted");

        shell.Navigate(SectionKey.Settings);
        shell.SettingsPage.Sections.Restore(SettingsViewModel.AboutKey);
        host.Settle();
        var view = Descendants<SettingsView>(window).Single();
        var button = (Button)view.FindName("CheckRelease");
        var open = (Button)view.FindName("OpenRelease");
        var update = shell.SettingsPage.ApplicationUpdate;
        Check(button.IsVisible && !open.IsVisible && releases.Request is null, "Opening settings triggered an update check");
        Check(ReferenceEquals(button.Command, update.CheckCommand), "Wrong command on the release button");
        Check(ApplicationRelease.TryParseNumber(ApplicationRelease.VersionText, out var current), "Bad application version");
        var next = $"v{current.Major + 2}";
        releases.Tag = next;
        Await(update.CheckCommand.ExecuteAsync(null));
        host.Settle();
        Check(releases.Request?.AbsoluteUri == "https://api.github.com/repos/TheVSAKeeper/AIUpdater/releases?per_page=100" &&
            update.AvailableTag == next && open.IsVisible && links.Opened is null, "New release was not offered for manual download");
        var changes = (TextBlock)view.FindName("ReleaseChanges");
        Check(changes.IsVisible && changes.Text.Contains("Ускорена проверка") && changes.Text.Contains("Добавлен поиск")
            && !changes.Text.Contains("Лишний пункт") && changes.Text.Split("Ускорена проверка").Length == 2,
            "The release range is incomplete or contains unrelated changes");
        Render(view, System.IO.Path.Combine(output, "release-history.png"), 960, 600);
        open.Command.Execute(null);
        Check(links.Opened == $"https://github.com/TheVSAKeeper/AIUpdater/releases/tag/{next}",
            "Release button trusted a URL from the response or opened the wrong release");
        links.Opened = null;

        foreach (var (tag, prerelease, complete, expected) in new[]
        {
            (update.CurrentVersion, false, true, StatusSeverity.Success),
            (next, true, true, StatusSeverity.Warning),
            (next, false, false, StatusSeverity.Warning),
            ("v6.0.0", false, true, StatusSeverity.Warning),
            ("v6/other", false, true, StatusSeverity.Warning),
            ("", false, true, StatusSeverity.Error),
        })
        {
            releases.Tag = tag;
            releases.Prerelease = prerelease;
            releases.Complete = complete;
            Await(update.CheckCommand.ExecuteAsync(null));
            host.Settle();
            Check(update.Severity == expected && !update.HasRelease && !open.IsVisible && !changes.IsVisible &&
                update.Changes.Length == 0 && !update.OpenReleaseCommand.CanExecute(null),
                $"Release link remained active after checking {tag}");
        }

        releases.WaitForCancellation = true;
        var pending = update.CheckCommand.ExecuteAsync(null);
        Check(update.CheckCommand.IsRunning && !update.CheckCommand.CanExecute(null), "Two simultaneous release checks were allowed");
        update.CheckCancelCommand.Execute(null);
        Await(pending);
        Check(update.Status == "Проверка отменена." && !update.HasRelease && links.Opened is null, "Cancellation started an external action");
        Console.WriteLine("PASS: manual GitHub check, release format, assets, trusted link, failure and cancellation");
    }

    private sealed class ReleaseResponses : HttpMessageHandler
    {
        public Uri? Request { get; private set; }
        public string Tag { get; set; } = "";
        public bool Prerelease { get; set; }
        public bool Complete { get; set; } = true;
        public bool WaitForCancellation { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request.RequestUri;
            if (WaitForCancellation) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (Tag.Length == 0) throw new HttpRequestException("offline");
            if (Request!.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal))
            {
                int major = int.Parse(Tag[1..], System.Globalization.CultureInfo.InvariantCulture);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[]
                    {
                        new { tag_name = Tag, body = "## Изменения\n- Ускорена проверка", prerelease = false },
                        new { tag_name = $"v{major - 1}.1", body = "## Изменения\n- Лишний пункт", prerelease = true },
                        new { tag_name = $"v{major - 1}", body = "## Изменения\n- Добавлен поиск", prerelease = false },
                        new { tag_name = $"v{major - 2}", body = "## Изменения\n- Лишний пункт", prerelease = false },
                    }),
                };
            }
            var files = new[] { $"AIUpdater-{Tag}-win-x64.zip", $"AIUpdater-{Tag}-win-x64-portable.zip", "SHA256SUMS.txt" };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    tag_name = Tag,
                    body = "## Изменения\n- Ускорена проверка",
                    html_url = "https://untrusted.invalid/",
                    prerelease = Prerelease,
                    assets = files.Take(Complete ? 3 : 2).Select(name => new { name, size = 123, browser_download_url = "https://untrusted.invalid/" }),
                }),
            };
        }
    }

    private sealed class ReleaseLinks : IShellLauncher
    {
        public string? Opened { get; set; }
        public bool Open(string pathOrUrl) { Opened = pathOrUrl; return true; }
        public bool Reveal(string path) => throw new NotSupportedException();
        public bool Start(string executable, params string[] arguments) => throw new NotSupportedException();
    }
}
