using AIUpdater.Models.Discovery;
using KeepShell.Views.Controls;

namespace AIUpdater.ViewModels.Discovery;

public sealed class DiscoveryRow(DiscoveredComponent item, bool watched)
{
    public DiscoveredComponent Item => item;
    public bool IsWatched => watched;
    public bool CanMonitor => DiscoveredComponent.SupportsWatch(item.Id);
    public bool HasUpdate => !item.IsStale && !item.IsMissing && item.Comparison == VersionComparison.Update;
    public bool HasProblems => item.IsStale || item.IsMissing || item.Problems.Length > 0;
    public bool HasLocation => item.Location.Length > 0;
    public bool HasCommand => item.Command.Length > 0;
    public bool HasDependencies => item.Dependencies.Length > 0;
    public bool HasVersions => item.Version.Length > 0 || item.Available.Length > 0;
    public bool CanRemove => item.Target != null && !item.IsStale && !item.IsMissing;
    public bool CanUpdate => CanRemove && HasUpdate;
    public string Name => item.Name;
    public string InstalledLabel => item.IsMissing || item.IsStale ? "Последняя версия на ПК" : "Установлено";
    public string Installed => item.Version == "" ? "Не определена" : item.Version;
    public string Available => item.Available.Length > 0 ? item.Available :
        item.Comparison == VersionComparison.Current ? "Нет более новой" : "Нет данных";
    public string ActiveLabel => item.IsActive ? "Активная команда" : "Первая команда в PATH";
    public string WatchLabel => watched ? "Снять с контроля" : "Под контроль";
    public string Status => item switch
    {
        { IsMissing: true } => "Не найдено",
        { IsStale: true } => "Старая запись",
        _ when HasUpdate && HasProblems => "Проверьте перед обновлением",
        _ when HasProblems => "Нужна проверка",
        _ when HasUpdate => "Есть обновление",
        { IsDisabled: true } => "Отключён в IDE",
        { Comparison: VersionComparison.Current } => "Актуально",
        { Comparison: VersionComparison.Ahead } => "Новее каталога",
        { Group: ComponentGroup.Diagnostics } => "Проверено",
        _ => "Установлено",
    };
    public string ListDetail => string.Join(" · ", new[]
    {
        item.Group == ComponentGroup.Extension ? item.Source : "",
        item is { Group: ComponentGroup.Extension, IsDisabled: true } && !HasProblems ? "Отключён" : "",
        item.Version,
        item.Group == ComponentGroup.Extension && !HasProblems && !HasUpdate ? "" :
            HasUpdate && HasProblems ? "Нужна проверка" : Status,
    }.Where(v => v.Length > 0));
    public string Summary => string.Join(" · ", new[] { Name, ListDetail, watched ? "Под контролем" : "" }.Where(s => s != ""));
    public string Checked => item.CheckedAt == default ? "" : "Проверено " + item.CheckedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string DependenciesTitle => $"Связи и требования · {item.Dependencies.Length}";
    public string ProblemText => string.Join(Environment.NewLine, item.Problems);
    public string NotesText => string.Join(Environment.NewLine, item.Notes);
    public bool HasNotes => item.Notes.Length > 0;
    public bool HasWarnings => item.Problems.Length > 0;
    public IconKind Icon => item.Group switch
    {
        ComponentGroup.Applications => IconKind.Box,
        ComponentGroup.Environment => IconKind.Layers,
        ComponentGroup.Interpreter => IconKind.Terminal,
        ComponentGroup.Ide => IconKind.Code,
        ComponentGroup.Extension => IconKind.Package,
        ComponentGroup.Agent => IconKind.Bell,
        _ => IconKind.FolderSearch,
    };

    internal bool Matches(string query) => query.Length == 0 || new[] { Name, item.Source, item.Location,
        item.Version, item.Available, item.Command, item.Id, Status, NotesText, ProblemText }
        .Concat(item.Dependencies).Any(text => text.Contains(query, StringComparison.OrdinalIgnoreCase));

    internal string Manager => item.Id switch
    {
        "app:lm-studio" => "https://lmstudio.ai/download",
        "app:opencode-desktop" => "https://opencode.ai/download",
        "app:vscode" => "https://code.visualstudio.com/download",
        "app:go" => "https://go.dev/dl/",
        "app:nvm" => "https://github.com/nvm-windows/nvm/releases",
        "app:uv" => "https://docs.astral.sh/uv/getting-started/installation/",
        "app:rustup" => "https://rustup.rs/",
        "retired:google-jules" => "https://jules.google/docs/changelog",
        "cli:huggingface" => "https://pypi.org/project/huggingface-hub/",
        "dotnet:hosts" => "https://dotnet.microsoft.com/download",
        _ when item.Id.StartsWith("python:") => "https://docs.astral.sh/uv/concepts/python-versions/",
        _ when item.Id.StartsWith("node:") => "https://nodejs.org/en/download",
        _ when item.Id.StartsWith("rust:") => "https://rust-lang.github.io/rustup/",
        _ when item.Group == ComponentGroup.Extension => "https://plugins.jetbrains.com/",
        _ when item.Group == ComponentGroup.Ide => "https://www.jetbrains.com/products/",
        _ when item.Group == ComponentGroup.Agent => "https://www.jetbrains.com/help/ai-assistant/acp.html",
        _ when item.Id.StartsWith("app:") => "ms-settings:appsfeatures",
        _ => "",
    };
    public bool HasManager => Manager.Length > 0;
    public string ManagerLabel => !CanMonitor ? "О закрытии сервиса" : Manager == "ms-settings:appsfeatures" ? "Приложения Windows" : "Сайт разработчика";
}

public sealed record DiscoveryFilter(string Caption, Func<DiscoveryRow, bool> Includes);
