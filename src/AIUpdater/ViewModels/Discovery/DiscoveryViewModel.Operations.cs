using AIUpdater.Models.Discovery;
using AIUpdater.Bootstrap;
using AIUpdater.Services.Discovery;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;
using System.Diagnostics;

namespace AIUpdater.ViewModels.Discovery;

internal sealed record DiscoveryRun(string Summary, bool Failed);

public sealed partial class DiscoveryViewModel
{
    private CancellationTokenSource? _cancellation;
    private TaskCompletionSource? _finished;

    public bool IsBusy
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(EmptyText));
            NotifyActions();
        }
    }

    public bool IsChanging
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(Caption));
            NotifyActions();
        }
    }

    public string Caption => IsChanging ? "Работает установщик WinGet. Дождитесь завершения." : "Проверка обнаруженных компонентов";

    internal void SetUpdaterRunning(bool running)
    {
        _updaterRunning = running;
        NotifyActions();
    }

    private bool CanWatchCheck() => CanInteract && WatchCount > 0;
    private bool CanStop() => IsBusy && !IsChanging;
    private bool CanUpdate() => CanSelect() && Selected!.CanUpdate;
    private bool CanRemove() => CanSelect() && Selected!.CanRemove;

    private void NotifyActions()
    {
        OnPropertyChanged(nameof(CanInteract));
        ScanCommand.NotifyCanExecuteChanged();
        CheckWatchedCommand.NotifyCanExecuteChanged();
        CheckItemCommand.NotifyCanExecuteChanged();
        ToggleWatchCommand.NotifyCanExecuteChanged();
        AddProjectCommand.NotifyCanExecuteChanged();
        RemoveProjectCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task ScanAsync()
    {
        if (!CanInteract) return;
        Show("inventory");
        await RunAsync(null, default);
    }

    [RelayCommand(CanExecute = nameof(CanWatchCheck))]
    private async Task CheckWatchedAsync()
    {
        if (CanWatchCheck()) await CheckMonitoredAsync(default);
    }

    internal Task<DiscoveryRun> CheckMonitoredAsync(CancellationToken token) =>
        RunAsync(_preferences.Current.Watched, token);

    [RelayCommand(CanExecute = nameof(CanSelect))]
    private async Task CheckItemAsync()
    {
        if (CanSelect()) await RunAsync([Selected!.Item.Id], default);
    }

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private Task UpdateAsync() => ConfirmChangeAsync(false);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => ConfirmChangeAsync(true);

    private async Task ConfirmChangeAsync(bool remove)
    {
        if (!(remove ? CanRemove() : CanUpdate()) || Selected is not { } row) return;
        var item = row.Item;
        var message = remove
            ? $"Удалить {item.Name} {item.Version} через WinGet? Зависимые инструменты могут перестать работать."
            : $"Обновить {item.Name} с {item.Version} до {item.Available} через WinGet?";
        message += Environment.NewLine + Environment.NewLine + item.Location;
        if (!await _dialogs.ConfirmAsync(message, remove ? "Удаление компонента" : "Обновление компонента",
                remove ? "Удалить" : "Обновить") || !CanInteract || Selected != row) return;
        await RunAsync([item.Id], default, item, remove);
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        if (CanStop()) _cancellation?.Cancel();
    }

    internal Task StopAsync()
    {
        var task = _finished?.Task ?? Task.CompletedTask;
        Stop();
        return task;
    }

    private async Task<DiscoveryRun> RunAsync(string[]? ids, CancellationToken token,
        DiscoveredComponent? change = null, bool remove = false)
    {
        if (IsBusy) return new("Проверка обнаруженных компонентов уже выполняется.", true);
        var started = Stopwatch.GetTimestamp();
        var action = change != null ? remove ? "удаление" : "обновление" :
            ids == null ? "полный поиск" : "выборочная проверка";
        using var source = _cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IsBusy = true;
        try
        {
            await EnsureLoadedAsync();
            source.Token.ThrowIfCancellationRequested();
            var request = new DiscoveryRequest(ids, _preferences.Current.ProjectRoots);
            string? actionError = null;
            if (change != null)
            {
                IsChanging = true;
                Notice = Caption;
                try { await _scanner.ChangeAsync(change, remove, source.Token); }
                catch (Exception ex) when (ExpectedFailure(ex))
                {
                    _logger.DiscoveryChangeFailed(action, ex.GetType().Name);
                    actionError = ex is InvalidOperationException
                        ? "Установка изменилась. Проверьте новые сведения перед повтором."
                        : "WinGet не подтвердил действие. Проверьте состояние установки.";
                }
            }

            Notice = change == null ? "Идёт проверка. Установленные программы не изменяются." : "Сверяем результат с установленной версией.";
            var snapshot = await _scanner.ScanAsync(request, source.Token);
            var current = change == null ? null : snapshot.Items.FirstOrDefault(x => x.Id == change.Id &&
                string.Equals(x.Location, change.Location, StringComparison.OrdinalIgnoreCase));
            if (change != null && remove && current == null &&
                !await Task.Run(() => DiscoveryMachine.ConfirmedAbsent(change.Location), source.Token))
            {
                actionError ??= "Удаление не подтверждено. Проверьте прежнее расположение программы.";
                var issue = new DiscoveryIssue(change.Name, "Файл остался на диске или недоступен для проверки · " + change.Location);
                snapshot = snapshot with { Issues = [.. snapshot.Issues, issue] };
            }
            var watched = _preferences.Current.Names;
            var saved = true;
            try { _history = await Task.Run(() => _store.Save(snapshot, request, watched, source.Token, _history), source.Token); }
            catch (Exception ex) when (DiscoveryMachine.ReadError(ex))
            {
                _logger.DiscoveryHistorySaveFailed(ex.GetType().Name);
                _history = _history.Merge(snapshot, request, watched);
                saved = false;
            }
            Rebuild();

            var matched = snapshot.Items.Count(x => x.Comparison == VersionComparison.Update);
            var summary = ids is [_] && snapshot.Items is [var single]
                ? $"{single.Name} · " + (matched == 1 ? $"доступна версия {single.Available}." : new DiscoveryRow(single, false).Status + ".")
                : $"Обнаружено записей · {snapshot.Items.Length}. Обновлений · {matched}.";
            if (change == null && snapshot.Issues.Length == 0)
            {
                var found = snapshot.Items.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var missing = watched.Keys.Count(id => request.Includes(id) && !found.Contains(id));
                if (missing > 0)
                    summary = ids is [var only] ? $"Не найдено · {watched[only]}. Компонент остаётся под контролем."
                        : summary + $" Не найдено выбранных компонентов · {missing}.";
            }
            if (change != null)
            {
                var confirmed = remove ? current == null && snapshot.Issues.Length == 0 :
                    current?.Version == change.Available && current.Problems.Length == 0;
                if (!confirmed) actionError ??= "Ожидаемое изменение не подтверждено. Проверьте установку ещё раз.";
                summary = actionError ?? (remove ? $"Удаление {change.Name} подтверждено." :
                    $"{change.Name} обновлён до {change.Available}.");
            }

            if (snapshot.Issues.Length > 0) summary += " Проверка неполная. Подробности в истории.";
            if (!saved) summary += " Историю сохранить не удалось.";
            Notice = summary;
            var failed = actionError != null || !saved || snapshot.Issues.Length > 0;
            _logger.DiscoveryCompleted(action, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, snapshot.Items.Length,
                matched, snapshot.Items.Count(x => x.Problems.Length > 0), snapshot.Issues.Length, failed);
            return new(summary, failed);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            _logger.DiscoveryCancelled((long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Notice = "Проверка остановлена. Сохранены предыдущие результаты.";
            return new(Notice, false);
        }
        catch (Exception ex) when (ExpectedFailure(ex))
        {
            _logger.DiscoveryFailed(action, ex.GetType().Name);
            Notice = change == null ? "Не удалось завершить поиск. Проверьте источники и повторите попытку."
                : "Не удалось проверить результат действия. Повторите поиск.";
            return new(Notice, true);
        }
        finally
        {
            if (change != null && _history.Snapshot.Items.Contains(change))
            {
                _history = _history with
                {
                    Snapshot = _history.Snapshot with
                    {
                        Items = _history.Snapshot.Items.Select(x => x == change ? x with { Target = null, IsStale = true } : x).ToArray(),
                    },
                };
                Rebuild();
            }
            IsChanging = false;
            _cancellation = null;
            IsBusy = false;
            _finished.TrySetResult();
        }
    }

    private static bool ExpectedFailure(Exception ex) => DiscoveryMachine.ReadError(ex) ||
        ex is Win32Exception or InvalidOperationException or TimeoutException or System.Net.Http.HttpRequestException;
}
