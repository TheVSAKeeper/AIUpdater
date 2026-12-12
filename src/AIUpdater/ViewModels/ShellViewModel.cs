using AIUpdater.Bootstrap;
using AIUpdater.Models;
using AIUpdater.Services;
using AIUpdater.ViewModels.Discovery;
using KeepShell.Diagnostics;
using KeepShell.ViewModels;
using MahApps.Metro.IconPacks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel;

namespace AIUpdater.ViewModels;

public sealed class ShellViewModel : ShellViewModelBase, IAppNavigator, IDisposable
{
    private readonly Dictionary<string, NavigationItem> _pages;
    private readonly NavigationItem _settingsItem;
    private readonly NavigationItem _discoveryItem;
    private readonly IUpdaterDialogs _dialogs;
    private readonly PerformanceMonitor _monitor;
    private readonly ILogger _logger;
    private ToastViewModel? _operationResult;

    public ShellViewModel(MainViewModel updates, DiscoveryViewModel discovery, DotNetViewModel dotnet, ChangelogViewModel changelog,
        LogsViewModel appLogs, DiagnosticsViewModel diagnostics, PerformanceMonitor monitor, SettingsViewModel settings,
        ModalHostViewModel modal, ToastHostViewModel toasts, ShellPreferences preferences,
        AppNavigator navigator, IUpdaterDialogs dialogs, ILogger<ShellViewModel>? logger = null) : base(modal)
    {
        Updates = updates;
        Discovery = discovery;
        DotNet = dotnet;
        Changelog = changelog;
        AppLogs = appLogs;
        Diagnostics = diagnostics;
        SettingsPage = settings;
        Toasts = toasts;
        Preferences = preferences;
        _monitor = monitor;
        _dialogs = dialogs;
        _logger = logger ?? NullLogger<ShellViewModel>.Instance;
        var updatesItem = new NavigationItem("Обновления", PackIconLucideKind.RefreshCw, updates, key: SectionKey.Updates) { KeepAlive = true };
        _discoveryItem = new("Обнаружено", PackIconLucideKind.Search, discovery, key: SectionKey.Discovery) { KeepAlive = true };
        var dotnetItem = new NavigationItem(".NET", PackIconLucideKind.Layers, dotnet, key: SectionKey.DotNet) { KeepAlive = true };
        var changelogItem = new NavigationItem("Что нового", PackIconLucideKind.Newspaper, changelog, key: SectionKey.Changelog) { KeepAlive = true };
        var logsItem = new NavigationItem("Журнал", PackIconLucideKind.Terminal, updates.LogPanel, key: SectionKey.Logs) { KeepAlive = true, StartsGroup = true };
        var appLogsItem = new NavigationItem("Логи", PackIconLucideKind.ScrollText, appLogs, key: SectionKey.AppLogs) { KeepAlive = true };
        var diagnosticsItem = new NavigationItem("Диагностика", PackIconLucideKind.Gauge, diagnostics, key: SectionKey.Diagnostics);
        _settingsItem = new("Настройки", PackIconLucideKind.Settings, settings, key: SectionKey.Settings) { KeepAlive = true };
        foreach (var item in new[] { updatesItem, _discoveryItem, dotnetItem, changelogItem, logsItem, appLogsItem, diagnosticsItem }) Sections.Add(item);
        _pages = Sections.Append(_settingsItem).ToDictionary(item => item.Key, StringComparer.Ordinal);
        navigator.Attach(this);
        IsNavCollapsed = Preferences.NavCollapsed;
        Preferences.PropertyChanged += OnPreferencesChanged;
        Updates.PropertyChanged += OnUpdatesChanged;
        Discovery.PropertyChanged += OnDiscoveryChanged;
        Selected = _pages.GetValueOrDefault(Preferences.LastPage) ?? updatesItem;
    }

    public MainViewModel Updates { get; }
    public DiscoveryViewModel Discovery { get; }
    public DotNetViewModel DotNet { get; }
    public ChangelogViewModel Changelog { get; }
    public LogsViewModel AppLogs { get; }
    public DiagnosticsViewModel Diagnostics { get; }
    public SettingsViewModel SettingsPage { get; }
    public ToastHostViewModel Toasts { get; }
    public ShellPreferences Preferences { get; }
    public bool IsBusy => Updates.IsRunning || Discovery.IsBusy;
    public string OperationCaption => Updates.IsRunning ? Updates.StatusCaption : Discovery.IsBusy ? Discovery.Caption :
        Selected?.Key == SectionKey.Discovery ? Discovery.Summary : Updates.StatusCaption;
    public override IPageHeader? EffectivePageHeader => Preferences.ShowPageHeader ? CurrentPageHeader : null;

    public bool Navigate(string key)
    {
        if (Modal.HasActive)
        {
            _logger.ShellNavigationBlockedByModal(key);
            return false;
        }
        if (!_pages.TryGetValue(key, out var page))
        {
            _logger.ShellNavigationUnknownKey(key);
            return false;
        }
        Selected = page;
        _logger.ShellNavigated(key);
        return true;
    }

    public void ShowDotNet() => Navigate(SectionKey.DotNet);

    public void ShowChangelog(UpdateStage? stage = null)
    {
        if (stage is not null) Changelog.SelectStage(stage);
        Navigate(SectionKey.Changelog);
    }

    public void ShowSettings()
    {
        SettingsPage.ShowTranslation();
        Navigate(SectionKey.Settings);
    }

    protected override void NavigateToSettings() => Navigate(SectionKey.Settings);
    protected override IEnumerable<NavigationItem> GetExtraNavigationItems() => [_settingsItem];

    protected override void OnSelectionChanged(NavigationItem? value)
    {
        if (value is not null) Preferences.LastPage = value.Key;
        OnPropertyChanged(nameof(OperationCaption));
    }
    protected override void OnNavCollapsedChanged(bool value) => Preferences.NavCollapsed = value;

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellPreferences.EnableToastNotifications) && !Preferences.EnableToastNotifications)
            DismissOperationResult();
        if (e.PropertyName == nameof(ShellPreferences.NavCollapsed)) IsNavCollapsed = Preferences.NavCollapsed;
        OnPropertyChanged(nameof(EffectivePageHeader));
        OnPropertyChanged(nameof(ContentMargin));
    }

    private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsRunning))
        {
            _monitor.SetPhase(Updates.IsRunning ? "обновление" : null);
            OnPropertyChanged(nameof(IsBusy));
            DismissOperationResult();
            if (!Updates.IsRunning && Preferences.EnableToastNotifications)
            {
                _operationResult = Updates.LastRunHadErrors
                    ? Toasts.Show("Операция завершилась с ошибками.", "Открыть журнал",
                        () => Navigate(SectionKey.Logs), StatusSeverity.Error)
                    : Toasts.Show(Updates.OverallStatusText);
            }
        }
        if (e.PropertyName == nameof(MainViewModel.StatusCaption)) OnPropertyChanged(nameof(OperationCaption));
    }

    private void OnDiscoveryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiscoveryViewModel.Summary)) OnPropertyChanged(nameof(OperationCaption));
        if (e.PropertyName == nameof(DiscoveryViewModel.WatchUpdates))
        {
            _discoveryItem.BadgeCount = Discovery.WatchUpdates;
            _discoveryItem.BadgeHint = $"Обновлений под контролем · {Discovery.WatchUpdates}";
        }
        if (e.PropertyName is not (nameof(DiscoveryViewModel.IsBusy) or nameof(DiscoveryViewModel.Caption))) return;
        if (!Updates.IsRunning) _monitor.SetPhase(Discovery.IsBusy ? "обнаружение компонентов" : null);
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(OperationCaption));
    }

    private void DismissOperationResult()
    {
        if (_operationResult is null) return;
        Toasts.DismissCommand.Execute(_operationResult);
        _operationResult = null;
    }

    public override async Task<bool> RequestCloseAsync()
    {
        if (!IsBusy) return true;
        if (Discovery.IsChanging)
        {
            _dialogs.ShowMessage("WinGet выполняет изменение. Дождитесь проверки результата перед закрытием.", "AI Updater");
            return false;
        }
        var confirmed = await _dialogs.ConfirmAsync("Остановить текущую операцию и закрыть AI Updater?", "Закрытие приложения", "Остановить");
        _logger.ShellCloseConfirmedWhileBusy(confirmed);
        if (!confirmed) return false;
        await Updates.StopAsync();
        return true;
    }

    public void Dispose()
    {
        Preferences.PropertyChanged -= OnPreferencesChanged;
        Updates.PropertyChanged -= OnUpdatesChanged;
        Discovery.PropertyChanged -= OnDiscoveryChanged;
    }
}
