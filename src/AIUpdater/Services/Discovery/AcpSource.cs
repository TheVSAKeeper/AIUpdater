using AIUpdater.Models.Discovery;
using System.IO;
using System.Text.Json;

namespace AIUpdater.Services.Discovery;

internal static class AcpSource
{
    internal static void Collect(DiscoveryCollector data)
    {
        var installed = Path.Combine(data.Machine.Roaming, @"JetBrains\acp-agents\installed.json");
        if (!File.Exists(installed)) return;
        var db = DiscoveryCollector.Json(installed);
        if (db.ValueKind != JsonValueKind.Object || !db.TryGetProperty("agents", out var agents) || agents.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException();
        var disabled = db.TryGetProperty("disabledAgents", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToHashSet() : [];
        var registry = Path.Combine(data.Machine.Local, @"JetBrains\acp-agents\registry.json");
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        data.TryRead("Каталог ACP", () =>
        {
            if (!File.Exists(registry)) return;
            var cached = DiscoveryCollector.Json(registry);
            if (cached.ValueKind != JsonValueKind.Object || !cached.TryGetProperty("agents", out var array) || array.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException();
            foreach (var agent in array.EnumerateArray())
            {
                var id = DiscoveryCollector.Text(agent, "id");
                if (!versions.TryAdd(id, DiscoveryCollector.Text(agent, "version"))) versions[id] = "";
            }
        });
        foreach (var entry in agents.EnumerateObject())
        {
            data.Token.ThrowIfCancellationRequested();
            if (entry.Value.ValueKind != JsonValueKind.Object || !entry.Value.TryGetProperty("agent", out var agent))
            {
                data.Issues.Add(new("ACP", "В записи агента нет описания."));
                continue;
            }
            var id = DiscoveryCollector.Text(agent, "id");
            if (id.Length == 0)
            {
                data.Issues.Add(new("ACP", "Не указан идентификатор агента."));
                continue;
            }
            var name = DiscoveryCollector.Text(agent, "name");
            var version = DiscoveryCollector.Text(agent, "version");
            var policy = DiscoveryCollector.Text(entry.Value, "autoUpdatePolicy");
            var available = versions.GetValueOrDefault(id, "");
            var isDisabled = disabled.Contains(id) || disabled.Contains(entry.Name);
            var notes = new List<string> { "ID · " + id, isDisabled
                ? "Отключён в профиле." : "Зарегистрирован в профиле." };
            if (policy != "") notes.Add("Политика обновления · " + policy);
            if (File.Exists(registry)) notes.Add($"Локальный каталог от {File.GetLastWriteTime(registry):dd.MM.yyyy}. Проверка в сети не выполнялась.");
            var comparison = ComponentVersions.Compare(version, available);
            var problems = new List<string>();
            if (available == "") problems.Add("В локальном каталоге нет однозначной версии. Обновите каталог в IDE.");
            if (comparison == VersionComparison.Ahead) problems.Add("Каталог отстаёт от установки. Понижение версии не предлагается.");
            data.Items.Add(new("acp:" + id, name == "" ? id : name, ComponentGroup.Agent, version, installed, "JetBrains · ACP")
            {
                Available = available,
                IsDisabled = isDisabled,
                Comparison = comparison,
                Notes = notes.ToArray(),
                Problems = problems.ToArray(),
                Guidance = "Управляйте агентом и его разрешениями через настройки ACP в IDE.",
            });
        }
    }
}
