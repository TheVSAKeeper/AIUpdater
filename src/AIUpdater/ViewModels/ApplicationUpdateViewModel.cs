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
    private string _changes = "";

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
        Changes = "";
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

            IReadOnlyList<ReleaseInfo> history;
            try
            {
                history = await source.GetReleaseHistoryAsync(current, cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.ApplicationReleaseCheckFailed(error);
                history = [];
                Changes = "Не удалось загрузить историю. Попробуйте проверить обновления ещё раз.";
            }
            cancellationToken.ThrowIfCancellationRequested();
            var notes = new List<string>();
            foreach (var item in history.Prepend(release).DistinctBy(item => item.TagName))
            {
                if (item.Draft || item.Prerelease || !item.TagName.StartsWith('v') ||
                    !ApplicationRelease.TryParseNumber(item.TagName[1..], out var version) ||
                    version <= current || version > latest) continue;

                var groups = ReleaseChangelog.ExtractChangeGroups(item.Body);
                var lines = groups.SelectMany(group =>
                    (group.HasTitle ? new[] { group.Title! } : Array.Empty<string>())
                    .Concat(group.Items.SelectMany(change => change.Details.Prepend($"• {change.Summary}"))));
                if (groups.Count > 0) notes.Add(item.TagName + Environment.NewLine + string.Join(Environment.NewLine, lines));
            }
            if (Changes.Length > 0) notes.Add(Changes);
            Changes = string.Join(Environment.NewLine + Environment.NewLine, notes);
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
