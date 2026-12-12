using AIUpdater.Bootstrap;
using AIUpdater.Models.Discovery;
using KeepShell.Bootstrap;
using System.Text.Json;

namespace AIUpdater.Services.Discovery;

internal sealed record DiscoverySelection(string[] Watched, string[] ProjectRoots)
{
    public Dictionary<string, string> Names { get; init; } = [];

    internal DiscoverySelection Normalize()
    {
        var watched = Watched.Where(DiscoveredComponent.SupportsWatch).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return this with
        {
            Watched = watched,
            ProjectRoots = ProjectRoots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            Names = watched.ToDictionary(id => id, id => string.IsNullOrWhiteSpace(Names?.GetValueOrDefault(id))
                ? id : Names[id], StringComparer.OrdinalIgnoreCase),
        };
    }
}

internal sealed record DiscoveryPreferences(DiscoverySelection Current, DiscoverySelection? Previous)
{
    internal static DiscoveryPreferences Load(ISettingsStore settings, out string notice)
    {
        notice = "";
        var text = settings.GetStringValue(SettingsKeys.DiscoverySelection);
        if (!string.IsNullOrEmpty(text))
        {
            try
            {
                var value = JsonSerializer.Deserialize<DiscoveryPreferences>(text);
                if (value != null && Valid(value.Current) && (value.Previous == null || Valid(value.Previous)))
                    return new(value.Current.Normalize(), value.Previous?.Normalize());
            }
            catch (JsonException) { }
            notice = "Не удалось прочитать выбор контроля. Проверьте настройки перед сохранением.";
        }
        return new(new([], []), null);
    }

    private static bool Valid(DiscoverySelection? value) => value is { Watched: not null, ProjectRoots: not null } &&
        value.Watched.All(id => !string.IsNullOrWhiteSpace(id)) &&
        value.ProjectRoots.All(DiscoveryMachine.LocalPath);

    internal DiscoveryPreferences Save(ISettingsStore settings, DiscoverySelection selection)
    {
        var next = new DiscoveryPreferences(selection.Normalize(), Current);
        settings.SetValue(SettingsKeys.DiscoverySelection, JsonSerializer.Serialize(next));
        return next;
    }
}
