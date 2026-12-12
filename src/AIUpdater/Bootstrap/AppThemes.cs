using KeepShell.Bootstrap;

namespace AIUpdater.Bootstrap;

internal static class AppThemes
{
    internal const string Key = "aiupdater-dark";

    internal static void Register()
    {
        ThemeManager.Register(new ThemeDefinition(Key,
            new Uri("pack://application:,,,/AIUpdater;component/Resources/Themes/DarkGreen.xaml"),
            new Uri("pack://application:,,,/KeepShell;component/Resources/Themes/Tokens.xaml"),
            IsDark: true, SuppressTransition: true) { DisplayName = "AI Updater" });
        ThemeManager.Register(ThemeManager.DefaultLight);
        ThemeManager.Register(ThemeManager.DefaultDark);
    }

    internal static void Apply(ISettingsStore settings)
    {
        ThemeManager.Apply(ThemeManager.Find(settings.GetStringValue(ThemeManager.SettingsKeyName))?.Key ?? Key);
        FontScaleManager.Initialize(settings.GetDouble(SettingsKeys.FontScale, FontScaleManager.DefaultScale));
        ViewLocator.InstallIntoApplication();
    }
}
