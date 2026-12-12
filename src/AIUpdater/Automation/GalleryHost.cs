using AIUpdater.Bootstrap;
using AIUpdater.Models;
using AIUpdater.Services;
using AIUpdater.Services.Discovery;
using AIUpdater.ViewModels;
using AIUpdater.Views;
using KeepShell.Automation;
using KeepShell.Bootstrap;
using KeepShell.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;

namespace AIUpdater.Automation;

internal sealed class GalleryHost(
    MainWindow window,
    IReadOnlyList<string> pages,
    ILogger<App> appLogger,
    ILogger<FileStageResultStore> resultStoreLogger,
    ILogger<DotNetPackageService> dotNetLogger,
    AppPaths paths) : IGalleryHost
{
    private static readonly string[] PageKeys = [SectionKey.Updates, SectionKey.Discovery, SectionKey.DotNet, SectionKey.Changelog,
        SectionKey.Logs, SectionKey.AppLogs, SectionKey.Diagnostics, SectionKey.Settings, SettingsViewModel.AppearanceKey,
        SettingsViewModel.AboutKey, "confirmation"];
    private readonly ShellViewModel _shell = window.ViewModel;
    public string AppName => "AI Updater";
    public string AppVersion => _shell.AppVersion;
    public Window Window => window;
    public IReadOnlyList<GalleryCase> Cases { get; } = pages.Select(key => new GalleryCase(key == "confirmation" ? "dialog" : GalleryCase.PageKind, key)).ToArray();

    internal static GalleryArguments ParseArguments(IEnumerable<string> args)
    {
        AppThemes.Register();
        var arguments = GalleryArguments.Parse(args, new GalleryDefaults
        {
            Directory = Path.Combine(Environment.CurrentDirectory, "artifacts", "gallery"),
            Themes = [AppThemes.Key],
        }, (requested, unknown) =>
        {
            foreach (var key in requested.Where(key => !PageKeys.Contains(key))) unknown.Add(key);
            var known = requested.Where(PageKeys.Contains).Distinct().ToArray();
            return known.Length == 0 ? PageKeys : known;
        });
        if (arguments.Unknown.Count != 0)
        {
            throw new ArgumentException($"Неизвестные параметры, страницы или темы галереи: {string.Join(", ", arguments.Unknown)}.");
        }
        return arguments;
    }

    internal static async Task<int> RunAsync(IEnumerable<string> args)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var arguments = ParseArguments(args);
        var paths = new AppPaths(Path.Combine(Path.GetFullPath(arguments.Directory), ".state", Guid.NewGuid().ToString("N")), AppContext.BaseDirectory);
        ISettingsStore settings = new SettingsStore(paths.SettingsFile);
        try
        {
            settings.SetValue(SettingsKeys.TranslationSelection, JsonSerializer.Serialize(new TranslationAgentSelection { BackendId = "antigravity", Automatic = false }));
            settings.SetDouble(SettingsKeys.FontScale, arguments.FontScale);
            settings.SetValue(ThemeManager.SettingsKeyName, arguments.Themes[0]);
            AppThemes.Apply(settings);
            using var logging = KeepShellLogging.Bootstrap(new() { LogsDirectory = paths.LogsDirectory, FileNamePrefix = "app-", WriteToDebug = false });
            using var services = App.ConfigureServices(settings, logging, paths, ConfigureDemo);
            var galleryLogger = services.GetRequiredService<ILogger<GalleryHost>>();
            galleryLogger.GalleryStarted(arguments.Directory, arguments.Pages.Count, arguments.FontScale);
            var host = Create(services, arguments.Pages);
            var exitCode = await GalleryRunner.RunAsync(host, arguments);
            galleryLogger.GalleryCompleted(exitCode, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return exitCode;
        }
        finally { settings.Close(); }
    }

    internal static void ConfigureDemo(IServiceCollection collection)
    {
        var backend = new GalleryBackend();
        collection.AddSingleton<IChangelogContentFetcher>(backend);
        collection.AddSingleton<IUpdaterProcessRunner>(backend);
        collection.AddSingleton<IDotNetPackageService>(backend);
        collection.AddSingleton<IDiscoveryScanner, GalleryDiscoveryScanner>();
        collection.AddSingleton<IChangelogTranslator, GalleryTranslator>();
        collection.AddHttpClient(GitHubReleaseSource.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new DemoReleaseHandler());
    }

    internal static GalleryHost Create(IServiceProvider services, IReadOnlyList<string> pages)
    {
        var window = services.GetRequiredService<MainWindow>();
        services.GetRequiredService<KeepShell.Diagnostics.PerformanceMonitor>().ReportStartup(TimeSpan.FromMilliseconds(420));
        services.GetRequiredService<KeepShell.Diagnostics.DiagnosticsCollector>().CaptureMachine(window);
        return new GalleryHost(window, pages, services.GetRequiredService<ILogger<App>>(),
            services.GetRequiredService<ILogger<FileStageResultStore>>(),
            services.GetRequiredService<ILogger<DotNetPackageService>>(), services.GetRequiredService<AppPaths>());
    }

    public async Task ArrangeAsync()
    {
        foreach (var stage in _shell.Updates.Stages) stage.SetCheckResult("CURRENT", "1.0.0");
        _shell.Updates.Stages.Single(stage => stage.Id == "Claude Code").SetCheckResult("AVAILABLE", "2.0.0", "2.1.0");
        _shell.Updates.LogPanel.GeneralLogText = "[12:00:00] Проверка инструментов завершена.\n[12:00:01] Доступно обновление Claude Code: 2.0.0 → 2.1.0.\n[12:00:02] Выберите компоненты на странице «Обновления».";
        foreach (var vendor in _shell.Updates.Vendors) _shell.Updates.RefreshVendorSummary(vendor);
        var selected = _shell.Updates.Stages.Single(stage => stage.Id == "Claude Code");
        _shell.Changelog.SelectStage(selected);
        _shell.Changelog.RenderDocument(new ChangelogDocument
        {
            StageId = selected.Id,
            UpdatedAt = new DateTimeOffset(2026, 11, 11, 12, 0, 0, TimeSpan.Zero),
            Releases = [new ChangelogRelease
            {
                Version = "2.1.0", Title = "Claude Code 2.1.0", PublishedAt = "2026-11-11",
                Summary = "Обновления командной строки и исправления стабильности.",
                Groups = [new ChangelogGroup { Category = ChangeCategory.Changed, Title = "Изменения", Items = ["Улучшен запуск задач в CLI.", "Сохранён контекст при переключении рабочих разделов."] }],
            }],
        }, selected);
        _shell.DotNet.ArrangeCatalog(GalleryBackend.CreateCatalogSnapshot());
        resultStoreLogger.StageResultsLoaded(_shell.Updates.Stages.Count, paths.ResultsFile);
        dotNetLogger.DotNetCatalogLoaded(4, 2, 3, 1, false, 185);
        appLogger.AppStarted(420);
        await Task.Delay(260);
    }

    public async Task<GalleryShot> CaptureAsync(GalleryCase item, GalleryContext context)
    {
        MessageDialogViewModel? dialog = null;
        if (item.Name == "confirmation")
        {
            _shell.Navigate(SectionKey.Updates);
            dialog = new("Удаление компонента", "Удалить Claude Code с этого компьютера?", true, "Удалить");
            _ = _shell.Modal.ShowAsync(dialog);
        }
        else if (item.Name is SettingsViewModel.AppearanceKey or SettingsViewModel.AboutKey)
        {
            _shell.Navigate(SectionKey.Settings);
            _shell.SettingsPage.Sections.Restore(item.Name);
        }
        else if (item.Name == SectionKey.Settings) _shell.ShowSettings();
        else if (item.Name == SectionKey.Discovery)
        {
            _shell.Navigate(SectionKey.Discovery);
            if (!_shell.Discovery.HasRows)
            {
                await _shell.Discovery.ScanCommand.ExecuteAsync(null);
                _shell.Discovery.ToggleWatchCommand.Execute(null);
            }
        }
        else _shell.Navigate(item.Name);
        try
        {
            await context.SettleAsync();
            return context.Save(item.Name);
        }
        finally { dialog?.CancelCommand.Execute(null); }
    }

    private sealed class DemoReleaseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { tag_name = "v" + ApplicationRelease.VersionText, assets = Array.Empty<object>() }),
            });
    }

    private sealed class GalleryBackend : IChangelogContentFetcher, IUpdaterProcessRunner, IDotNetPackageService
    {
        private const string Notes = "## 2.1.0\n\n### Changed\n- Improved CLI startup";
        private const string CodexNotes = "<li data-codex-topics=\"codex-app\"><time>2026-11-11</time><h3>Codex app 2.1.0</h3><article><h3>Changed</h3><ul><li>Improved CLI startup</li></ul></article></li>";
        private static string GetNotes(ChangelogSource source) => string.Equals(source.Format, "codex-app", StringComparison.OrdinalIgnoreCase) ? CodexNotes : Notes;
        public Task<string> FetchAsync(ChangelogSource source, CancellationToken cancellationToken) => Task.FromResult(GetNotes(source));
        public Task<(string Content, string? ETag, bool NotModified)> FetchWithETagAsync(ChangelogSource source, string? cachedETag, CancellationToken cancellationToken) => Task.FromResult((GetNotes(source), (string?)null, false));
        public Task<string> DownloadUrlAsync(string url, CancellationToken cancellationToken) => Task.FromResult(Notes);
        public Task<string> RunCommandAsync(string executable, IReadOnlyList<string> arguments, int timeoutSeconds, CancellationToken cancellationToken) => Task.FromResult("");
        public string? FindAgyExecutable() => null;
        public Task<int> RunAsync(UpdaterProcessRequest request, Func<string, bool, Task> onOutputChunk, Func<bool, Task> onStreamCompleted, CancellationToken cancellationToken) => Task.FromException<int>(new InvalidOperationException("Запуск обновлений недоступен в галерее."));
        public Task<DotNetCatalogSnapshot> LoadCatalogAsync(bool forceRefresh, bool includePrerelease, CancellationToken cancellationToken) => Task.FromResult(CreateCatalogSnapshot());

        public static DotNetCatalogSnapshot CreateCatalogSnapshot() => new(
        [
            new DotNetChannelInfo(
                "11.0",
                DotNetReleaseType.Sts,
                DotNetSupportPhase.Active,
                "11.0.0",
                "11.0.100",
                "11.0.0",
                "2028-05-14",
                [
                    new DotNetPackageEntry("11.0", DotNetPackageKind.Sdk, [], "11.0.100", "11.0.100", false, []),
                    new DotNetPackageEntry("11.0", DotNetPackageKind.DesktopRuntime, [], "11.0.0", "11.0.0", false, []),
                    new DotNetPackageEntry("11.0", DotNetPackageKind.AspNetCoreRuntime, [], "11.0.0", "11.0.0", false, []),
                    new DotNetPackageEntry("11.0", DotNetPackageKind.Runtime, [], "11.0.0", "11.0.0", false, []),
                ]),
            new DotNetChannelInfo(
                "10.0",
                DotNetReleaseType.Lts,
                DotNetSupportPhase.Active,
                "10.0.5",
                "10.0.202",
                "10.0.5",
                "2028-11-14",
                [
                    new DotNetPackageEntry(
                        "10.0",
                        DotNetPackageKind.Sdk,
                        [new DotNetInstalledInstance("10.0.201", DotNetInstallOwner.MicrosoftInstaller, "Microsoft .NET SDK 10.0.201 (x64)")],
                        "10.0.202",
                        "10.0.202",
                        true,
                        [new DotNetSdkBandPlan("10.0.201", "10.0.202", true)]),
                    new DotNetPackageEntry(
                        "10.0",
                        DotNetPackageKind.DesktopRuntime,
                        [new DotNetInstalledInstance("10.0.5", DotNetInstallOwner.SharedWithSdk)],
                        "10.0.5",
                        "10.0.5",
                        false,
                        []),
                    new DotNetPackageEntry(
                        "10.0",
                        DotNetPackageKind.AspNetCoreRuntime,
                        [new DotNetInstalledInstance("10.0.5", DotNetInstallOwner.SharedWithSdk)],
                        "10.0.5",
                        "10.0.5",
                        false,
                        []),
                    new DotNetPackageEntry(
                        "10.0",
                        DotNetPackageKind.Runtime,
                        [new DotNetInstalledInstance("10.0.5", DotNetInstallOwner.SharedWithSdk)],
                        "10.0.5",
                        "10.0.5",
                        false,
                        []),
                ]),
            new DotNetChannelInfo(
                "8.0",
                DotNetReleaseType.Lts,
                DotNetSupportPhase.Eol,
                "8.0.25",
                "8.0.419",
                "8.0.25",
                "2026-11-10",
                [
                    new DotNetPackageEntry(
                        "8.0",
                        DotNetPackageKind.Sdk,
                        [new DotNetInstalledInstance("8.0.301", DotNetInstallOwner.ExternalOrVisualStudio)],
                        "8.0.320",
                        "8.0.419",
                        true,
                        [new DotNetSdkBandPlan("8.0.301", "8.0.320", true)],
                        ["8.0.419", "8.0.320", "8.0.206"]),
                ]),
            new DotNetChannelInfo(
                "3.1",
                DotNetReleaseType.Lts,
                DotNetSupportPhase.Eol,
                "3.1.32",
                "3.1.426",
                "3.1.32",
                "2022-12-13",
                [
                    new DotNetPackageEntry(
                        "3.1",
                        DotNetPackageKind.Sdk,
                        [],
                        "3.1.426",
                        "3.1.426",
                        false,
                        [],
                        ["3.1.426", "3.1.120"]),
                ]),
        ],
        new DateTimeOffset(2026, 11, 12, 12, 0, 0, TimeSpan.Zero));
    }

    private sealed class GalleryTranslator(TranslationAgentSettings settings) : IChangelogTranslator
    {
        public TranslationAgentSettings Settings => settings;
        public string DisplayName => "Галерея";
        public Task<bool> TranslateReleaseAsync(ChangelogRelease release, CancellationToken cancellationToken, bool forceRetranslate = false) => Task.FromResult(false);
    }
}
