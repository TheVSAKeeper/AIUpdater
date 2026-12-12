namespace AIUpdater.Models.Discovery;

public enum ComponentGroup
{
    None = 0,
    Applications = 1,
    Environment = 2,
    Interpreter = 3,
    Ide = 4,
    Extension = 5,
    Agent = 6,
    Diagnostics = 7,
}

public enum VersionComparison
{
    None = 0,
    Current = 1,
    Update = 2,
    Ahead = 3,
}

public sealed record DiscoveredComponent(
    string Id,
    string Name,
    ComponentGroup Group,
    string Version,
    string Location,
    string Source)
{
    public string Available { get; init; } = "";
    public VersionComparison Comparison { get; init; }
    public string Command { get; init; } = "";
    public bool IsActive { get; init; }
    public bool IsDisabled { get; init; }
    public string[] Dependencies { get; init; } = [];
    public string[] Notes { get; init; } = [];
    public string[] Problems { get; init; } = [];
    public string Guidance { get; init; } = "";
    public bool IsMissing { get; init; }
    public bool IsStale { get; init; }
    public DateTimeOffset CheckedAt { get; init; }

    internal WinGetTarget? Target { get; init; }
    internal string[] SdkVersions { get; init; } = [];
    internal string PinnedVersion { get; init; } = "";

    internal static bool SupportsWatch(string id) =>
        !id.StartsWith("retired:", StringComparison.OrdinalIgnoreCase) && !id.Equals("cli:jules", StringComparison.OrdinalIgnoreCase);

    internal static DiscoveredComponent Unseen(string id, string name, DateTimeOffset check = default) =>
        new(id, name, ComponentGroup.Diagnostics, "", "", "Под контролем")
        {
            IsMissing = check != default,
            IsStale = check == default,
            CheckedAt = check,
            Guidance = check == default
                ? "Сведений об установке нет. Проверьте компонент или снимите его с контроля."
                : "Проверка не нашла установку. Можно оставить её под контролем или исключить из проверки.",
        };
}

internal sealed record WinGetTarget(string Id, string Scope, string Installed, string Available, string Location, string Registration);

public sealed record DiscoveryIssue(string Source, string Message);

public sealed record DiscoverySnapshot(
    DateTimeOffset CheckedAt,
    DiscoveredComponent[] Items,
    DiscoveryIssue[] Issues);

public sealed record DiscoveryRequest(string[]? Monitored, string[] ProjectRoots)
{
    internal bool Includes(string id) =>
        Monitored is null || Monitored.Contains(id, StringComparer.OrdinalIgnoreCase);

    internal bool IncludesPrefix(string prefix) =>
        Monitored is null || Monitored.Any(id => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
