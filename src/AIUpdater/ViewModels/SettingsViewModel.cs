using AIUpdater.Bootstrap;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeepShell.Bootstrap;
using KeepShell.ViewModels;
using MahApps.Metro.IconPacks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AIUpdater.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IPageHeader
{
    public const string AppearanceKey = "appearance";
    public const string TranslationKey = "translation";
    public const string AboutKey = "about";
    private readonly ILogger _logger;

    public SettingsViewModel(
        ShellPreferences preferences,
        TranslationAgentViewModel agent,
        ThemeSelectionViewModel theme,
        ApplicationUpdateViewModel applicationUpdate,
        ISettingsStore settings,
        ILogger<SettingsViewModel>? logger = null)
    {
        Preferences = preferences;
        Agent = agent;
        Theme = theme;
        ApplicationUpdate = applicationUpdate;
        _logger = logger ?? NullLogger<SettingsViewModel>.Instance;
        Sections = new(new(AppearanceKey, "Внешний вид", PackIconLucideKind.Palette, "тема масштаб шрифт навигация обновления плитки уведомления"),
            new(TranslationKey, "Перевод", PackIconLucideKind.Languages, "агент модель CLI рассуждения"),
            new(AboutKey, "О программе", PackIconLucideKind.Info, "версия выпуск обновление программы GitHub"));
        Sections.Restore(settings.GetStringValue(SettingsKeys.SettingsSection));
        Sections.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsSectionList.SelectedPath)) settings.SetValue(SettingsKeys.SettingsSection, Sections.SelectedPath);
        };
        DiscardAgentChangesCommand = new RelayCommand(Agent.Reset);
        ResetAppearanceCommand = new RelayCommand(() =>
        {
            Theme.Select(AppThemes.Key);
            Preferences.FontScale = FontScaleManager.DefaultScale;
            Preferences.ShowPageHeader = true;
            Preferences.EnableToastNotifications = true;
            Preferences.NavCollapsed = false;
            Preferences.UseUpdateTiles = false;
            _logger.AppearanceResetToDefaults();
        });
    }

    public string PageTitle => "Настройки";
    public string PageDescription => "Оформление, перевод и версия приложения";
    public ApplicationUpdateViewModel ApplicationUpdate { get; }
    public ShellPreferences Preferences { get; }
    public ThemeSelectionViewModel Theme { get; }
    public TranslationAgentViewModel Agent { get; }
    public SettingsSectionList Sections { get; }
    public IRelayCommand DiscardAgentChangesCommand { get; }
    public IRelayCommand ResetAppearanceCommand { get; }
    public void ShowTranslation() => Sections.Restore(TranslationKey);
}
