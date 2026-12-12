using AIUpdater.Bootstrap;
using AIUpdater.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeepShell.Updates;
using KeepShell.ViewModels;
using Microsoft.Extensions.Logging;

namespace AIUpdater.ViewModels;

public sealed partial class ApplicationUpdateViewModel(
    IReleaseSource source,
    IUpdaterDialogs dialogs,
    ILogger<ApplicationUpdateViewModel> logger) : ObservableObject, IDisposable
{
    public string CurrentVersion => "v" + ApplicationRelease.VersionText;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private StatusSeverity _severity;

    public string? AvailableTag
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(HasRelease));
            OpenReleaseCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasRelease => AvailableTag is not null;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        AvailableTag = null;
        Severity = StatusSeverity.None;
        Status = "Проверяем выпуски на GitHub…";
        try
        {
            var release = await source.GetLatestReleaseAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (release is not { Draft: false, Prerelease: false } ||
                !release.TagName.StartsWith('v') ||
                !ApplicationRelease.TryParseNumber(release.TagName[1..], out var latest) ||
                !ApplicationRelease.TryParseNumber(ApplicationRelease.VersionText, out var current))
            {
                Severity = StatusSeverity.Warning;
                Status = "Не удалось определить версию стабильного выпуска. Повторите проверку позже.";
                return;
            }

            if (!UpdateVersioning.IsNewer(latest, current))
            {
                Severity = StatusSeverity.Success;
                Status = current == latest ? "Установлена последняя версия." : "Установленная версия новее опубликованной.";
                return;
            }

            if (!ApplicationRelease.HasWindowsPackages(release))
            {
                Severity = StatusSeverity.Warning;
                Status = $"Выпуск {release.TagName} ещё не готов к загрузке. Повторите проверку позже.";
                return;
            }

            AvailableTag = release.TagName;
            Severity = StatusSeverity.Success;
            Status = $"Доступна версия {AvailableTag}. Выберите нужный архив на странице выпуска.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "Проверка отменена.";
        }
        catch (Exception exception)
        {
            logger.ApplicationReleaseCheckFailed(exception);
            Severity = StatusSeverity.Error;
            Status = "Не удалось проверить выпуски на GitHub. Проверьте подключение и повторите попытку.";
        }
    }

    [RelayCommand(CanExecute = nameof(HasRelease))]
    private void OpenRelease()
    {
        if (AvailableTag is { } tag)
        {
            dialogs.OpenExternal($"https://github.com/{ApplicationRelease.Repository}/releases/tag/{tag}");
        }
    }

    public void Dispose() => CheckCommand.Cancel();
}
