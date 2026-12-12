using AIUpdater.Models.Discovery;
using AIUpdater.Services;
using AIUpdater.Services.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.ViewModels;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Windows.Input;

namespace AIUpdater.ViewModels.Discovery;

public sealed partial class DiscoveryViewModel : ObservableObject, IPageHeader, IPageRefresh
{
    private readonly IDiscoveryScanner _scanner;
    private readonly DiscoveryHistoryStore _store;
    private readonly ISettingsStore _settings;
    private readonly IUpdaterDialogs _dialogs;
    private readonly IFilePicker _picker;
    private readonly IClipboardService _clipboard;
    private readonly ILogger<DiscoveryViewModel> _logger;
    private DiscoveryPreferences _preferences;
    private DiscoveryHistory _history = DiscoveryHistory.Empty;
    private DiscoveryRow[] _all = [];
    private Task? _loading;
    private bool _updaterRunning;
    private DiscoveryFilter _filter;

    public DiscoveryViewModel(IDiscoveryScanner scanner, DiscoveryHistoryStore store, ISettingsStore settings,
        IUpdaterDialogs dialogs, IFilePicker picker, IClipboardService clipboard, ILogger<DiscoveryViewModel> logger)
    {
        _scanner = scanner;
        _store = store;
        _settings = settings;
        _dialogs = dialogs;
        _picker = picker;
        _clipboard = clipboard;
        _logger = logger;
        _preferences = DiscoveryPreferences.Load(settings, out var notice);
        _filter = Filters[0];
        Notice = notice;
    }

    public string PageTitle => "Обнаружено";
    public string PageDescription => "Программы и окружения";
    public ICommand RefreshCommand => ScanCommand;
    public string RefreshTooltip => "Найти компоненты и проверить версии";
    public int WatchCount => _preferences.Current.Watched.Length;
    public string WatchLabel => $"Проверить выбор · {WatchCount}";
    public bool HasNoChanges => Changes.Length == 0;
    public bool HasNoRows => !HasRows;
    public int WatchUpdates => _all.Where(x => x.IsWatched && x.HasUpdate)
        .Select(x => x.Item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    public string[] ProjectRoots => _preferences.Current.ProjectRoots;
    public string ProjectsLabel => $"Папки проектов · {ProjectRoots.Length}";
    public string HistoryLabel => $"История · {_history.Changes.Length}";
    public bool CanRestore => _preferences.Previous != null;
    public DiscoveryChange[] Changes => _history.Changes;
    public bool HasIssues => _history.Snapshot.Issues.Length > 0;
    public string Issues => string.Join(Environment.NewLine, _history.Snapshot.Issues.Select(x => x.Source + " · " + x.Message));
    public string Summary => _all.Length == 0 ? "Компоненты ещё не найдены" :
        $"Записей {_all.Length} · Обновлений {_all.Count(x => x.HasUpdate)} · Под контролем {WatchCount}";
    public bool CanInteract => !IsBusy && !_updaterRunning;
    public bool HasRows => Rows.Length != 0;
    public bool HasSelection => Selected != null;
    public string EmptyText => IsBusy ? "Проверяем компоненты…" : _all.Length == 0
        ? "Нажмите «Найти компоненты». Проверка сверит локальные установки с каталогами версий. Ничего не установится автоматически."
        : "Нет подходящих записей. Измените поиск или фильтр.";
    public string MatchCount => $"{Rows.Length} из {_all.Length}";
    public bool ShowInventory => !ShowProjects && !ShowHistory;

    public DiscoveryFilter[] Filters { get; } =
    [
        new("Все записи", _ => true),
        new("Под контролем", row => row.IsWatched),
        new("Есть обновления", row => row.HasUpdate),
        new("Нужна проверка", row => row.HasProblems),
        new("Приложения", row => row.Item.Group == ComponentGroup.Applications),
        new("Окружения", row => row.Item.Group is ComponentGroup.Environment or ComponentGroup.Interpreter),
        new("IDE", row => row.Item.Group == ComponentGroup.Ide),
        new("Плагины", row => row.Item.Group == ComponentGroup.Extension),
        new("Агенты ACP", row => row.Item.Group == ComponentGroup.Agent),
        new("Диагностика", row => row.Item.Group == ComponentGroup.Diagnostics),
    ];

    public DiscoveryFilter Filter
    {
        get => _filter;
        set { if (value != null && SetProperty(ref _filter, value)) ApplyFilter(); }
    }

    public string Query
    {
        get;
        set { if (SetProperty(ref field, value ?? "")) ApplyFilter(); }
    } = "";

    public DiscoveryRow[] Rows { get; private set => SetProperty(ref field, value); } = [];

    public DiscoveryRow? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(HasSelection));
            NotifyActions();
        }
    }

    public bool ShowHistory { get; private set => SetProperty(ref field, value); }
    public bool ShowProjects { get; private set => SetProperty(ref field, value); }
    public string Notice
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(HasNotice)); }
    } = "";
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            var result = await Task.Run(_store.Load);
            _history = result.History;
            if (result.Notice != "") Notice = result.Notice;
            else if (_history.Snapshot.CheckedAt != default && Notice == "")
                Notice = "Сохранённые результаты. Перед изменением проверьте установку.";
            Rebuild();
        }
        catch (Exception ex) when (DiscoveryMachine.ReadError(ex))
        {
            _logger.LogWarning("Discovery history could not be opened ({ErrorType})", ex.GetType().Name);
            Notice = "Не удалось открыть историю. Повторите поиск.";
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var selection = _preferences.Current.Names;
        var known = _history.Snapshot.Items.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unseen = selection.Where(x => !known.Contains(x.Key)).Select(x => DiscoveredComponent.Unseen(x.Key, x.Value));
        _all = _history.Snapshot.Items.Where(item => !item.IsMissing || selection.ContainsKey(item.Id)).Concat(unseen)
            .Select(item => new DiscoveryRow(item, selection.ContainsKey(item.Id)))
            .OrderBy(x => x.Item.Group).ThenByDescending(x => x.HasUpdate).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenByDescending(x => x.Item.IsActive).ThenBy(x => x.Item.Location, StringComparer.OrdinalIgnoreCase).ToArray();
        ApplyFilter();
        foreach (var name in new[] { nameof(Summary), nameof(WatchCount), nameof(WatchUpdates), nameof(Changes), nameof(HistoryLabel),
                     nameof(CanRestore), nameof(ProjectRoots), nameof(ProjectsLabel), nameof(Issues), nameof(HasIssues),
                     nameof(WatchLabel), nameof(HasNoChanges) })
            OnPropertyChanged(name);
        NotifyActions();
    }

    private void ApplyFilter()
    {
        var previous = Selected?.Item;
        var query = Query.Trim();
        Rows = _all.Where(row => Filter.Includes(row) && row.Matches(query)).ToArray();
        Selected = Rows.FirstOrDefault(x => x.Item.Id == previous?.Id && x.Item.Location == previous.Location)
            ?? Rows.FirstOrDefault(x => x.Item.Id == previous?.Id) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(MatchCount));
    }

    [RelayCommand]
    private void Show(string page)
    {
        ShowHistory = page == "history";
        ShowProjects = page == "projects";
        OnPropertyChanged(nameof(ShowInventory));
    }

    [RelayCommand(CanExecute = nameof(CanSelect))]
    private void ToggleWatch()
    {
        if (!CanSelect() || Selected is not { } row) return;
        var names = new Dictionary<string, string>(_preferences.Current.Names, StringComparer.OrdinalIgnoreCase);
        if (!names.Remove(row.Item.Id)) names.Add(row.Item.Id, row.Name);
        Save(_preferences.Current with { Watched = names.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray(), Names = names });
        var copies = _all.Count(x => string.Equals(x.Item.Id, row.Item.Id, StringComparison.OrdinalIgnoreCase));
        var label = copies > 1 ? $"{row.Name} (экземпляров · {copies})" : row.Name;
        Notice = row.IsWatched ? $"Из общей проверки исключено · {label}."
            : $"В общую проверку добавлено · {label}. Обновление вручную.";
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private void AddProject()
    {
        if (!CanInteract || _picker.PickFolder("Выберите папку с проектами") is not { } path) return;
        if (!DiscoveryMachine.LocalPath(path) || !Directory.Exists(path))
        {
            Notice = "Выберите доступную локальную папку.";
            return;
        }
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (ProjectRoots.Contains(root, StringComparer.OrdinalIgnoreCase)) return;
        Save(_preferences.Current with { ProjectRoots = [.. ProjectRoots, root] });
        Notice = "Папка добавлена. Запустите поиск для проверки проектов.";
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private void RemoveProject(string path)
    {
        if (!CanInteract || !ProjectRoots.Contains(path)) return;
        Save(_preferences.Current with { ProjectRoots = ProjectRoots.Where(x => x != path).ToArray() });
        Notice = "Папка исключена из следующей проверки. Файлы сохранены.";
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task RestoreAsync()
    {
        if (!CanUndo() || _preferences.Previous is not { } previous) return;
        if (!await _dialogs.ConfirmAsync($"Восстановить предыдущий выбор? Компонентов под контролем · {previous.Watched.Length}. " +
            $"Папок проектов · {previous.ProjectRoots.Length}. Установленные программы не изменятся.",
            "Восстановление выбора", "Восстановить") || !CanUndo() || previous != _preferences.Previous) return;
        Save(previous);
        Notice = "Восстановлен предыдущий выбор компонентов и папок.";
    }

    private void Save(DiscoverySelection value)
    {
        _preferences = _preferences.Save(_settings, value);
        Rebuild();
    }

    [RelayCommand]
    private void OpenManager()
    {
        if (Selected is { HasManager: true } row) _dialogs.OpenExternal(row.Manager);
    }

    [RelayCommand]
    private void CopyLocation()
    {
        if (Selected is { HasLocation: true } row)
            Notice = _clipboard.TrySetText(row.Item.Location) ? "Путь скопирован." : "Буфер обмена занят. Повторите попытку.";
    }

    private bool CanUndo() => CanInteract && CanRestore;
    private bool CanSelect() => CanInteract && Selected is { CanMonitor: true };
}
