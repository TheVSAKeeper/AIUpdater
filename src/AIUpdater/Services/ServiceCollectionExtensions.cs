using AIUpdater.Bootstrap;
using AIUpdater.Services.Discovery;
using AIUpdater.ViewModels;
using AIUpdater.ViewModels.Discovery;
using AIUpdater.Views;
using KeepShell.Bootstrap;
using KeepShell.Diagnostics;
using KeepShell.Services;
using KeepShell.Updates;
using KeepShell.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net.Http;

namespace AIUpdater.Services;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAIUpdater(this IServiceCollection services, ISettingsStore settings, KeepShellLogging logging, AppPaths paths)
    {
        services.AddSingleton(settings);
        services.AddSingleton(paths);
        services.AddKeepShellLogging(logging);
        services.AddKeepShell();
        services.AddKeepShellToasts();
        services.AddSingleton(new ErrorReportOptions
        {
            IssueRepo = static () => ApplicationRelease.Repository,
            LogFileGlobs = ["app-*.log", "log-*.log"],
            SessionStartMarker = "Оболочка AI Updater запущена",
        });
        services.AddSingleton<ErrorReportService>();
        services.AddKeepShellDiagnostics(new DiagnosticsOptions
        {
            AppName = "AIUpdater",
            AppVersion = ApplicationRelease.VersionText,
            DataDirectory = paths.DataDirectory,
        });
        foreach (var parser in ChangelogService.CreateDefaultParsers())
        {
            services.AddSingleton(parser);
        }
        services.AddSingleton<IChangelogRepository>(provider => new FileChangelogRepository(
            paths.ChangelogDirectory,
            provider.GetRequiredService<ILogger<FileChangelogRepository>>()));
        services.AddHttpClient(nameof(ChangelogContentFetcher), ChangelogContentFetcher.ConfigureClient)
            .ConfigurePrimaryHttpMessageHandler(ChangelogContentFetcher.CreateHandler);
        services.AddSingleton<IChangelogContentFetcher>(provider => new ChangelogContentFetcher(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ChangelogContentFetcher)),
            provider.GetRequiredService<ILogger<ChangelogContentFetcher>>()));
        services.AddSingleton<TranslationAgentSettings>();
        services.AddSingleton<TranslationAgentViewModel>();
        services.AddSingleton<IChangelogTranslator, AgentChangelogTranslator>();
        services.AddSingleton<IChangelogService, ChangelogService>();
        services.AddSingleton<IStageResultStore>(provider => new FileStageResultStore(
            paths.ResultsFile,
            provider.GetRequiredService<ILogger<FileStageResultStore>>()));
        services.AddSingleton<IUpdaterProcessRunner, PowerShellProcessRunner>();
        services.AddSingleton<UpdaterOutputParser>();
        services.AddSingleton<IUpdaterExecutionService, UpdaterExecutionService>();
        services.AddSingleton<AppNavigator>();
        services.AddSingleton<IAppNavigator>(provider => provider.GetRequiredService<AppNavigator>());
        services.AddSingleton<IUpdaterDialogs, UpdaterDialogs>();
        services.AddSingleton<IDotNetPackageService>(provider => new DotNetPackageService(
            provider.GetRequiredService<IChangelogContentFetcher>(),
            provider.GetRequiredService<AppPaths>(),
            logger: provider.GetRequiredService<ILogger<DotNetPackageService>>()));
        services.AddSingleton<IWinGetProcess, WinGetProcess>();
        services.AddSingleton<WinGetClient>();
        services.AddSingleton<DiscoveryMetadata>();
        services.AddSingleton<IDiscoveryScanner, DiscoveryScanner>();
        services.AddSingleton<DiscoveryHistoryStore>();
        services.AddSingleton<DiscoveryViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<DotNetViewModel>();
        services.AddSingleton<LogPanelViewModel>(provider => provider.GetRequiredService<MainViewModel>().LogPanel);
        services.AddSingleton<LogsViewModel>();
        services.AddSingleton<ChangelogViewModel>();
        services.AddSingleton<ShellPreferences>();
        services.AddSingleton<ThemeSelectionViewModel>();
        services.AddHttpClient(GitHubReleaseSource.HttpClientName, client =>
        {
            client.BaseAddress = new Uri("https://api.github.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AIUpdater");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        });
        services.AddSingleton<IUpdateRepositoryProvider>(new StaticUpdateRepositoryProvider(ApplicationRelease.Repository));
        services.AddSingleton<IReleaseSource, GitHubReleaseSource>();
        services.AddSingleton<ApplicationUpdateViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }
}
