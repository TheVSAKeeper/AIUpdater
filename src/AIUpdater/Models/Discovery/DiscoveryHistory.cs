namespace AIUpdater.Models.Discovery;

public sealed record DiscoveryChange(DateTimeOffset When, string Id, string Name, string Location, string Detail);

public sealed record DiscoveryHistory(Guid Revision, DiscoverySnapshot Snapshot, DiscoveryChange[] Changes)
{
    internal static readonly DiscoveryHistory Empty = new(Guid.Empty, new(default, [], []), []);

    internal DiscoveryHistory Merge(DiscoverySnapshot next, DiscoveryRequest request, IReadOnlyDictionary<string, string> watched)
    {
        static string Key(DiscoveredComponent item) => item.Id + "\0" + item.Location;
        var previous = Snapshot.Items.ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        var items = new List<DiscoveredComponent>();
        var changes = new List<DiscoveryChange>();
        var complete = next.Issues.Length == 0;
        var first = Snapshot.CheckedAt == default;
        void Record(DiscoveredComponent item, string detail) =>
            changes.Add(new(next.CheckedAt, item.Id, item.Name, item.Location, detail));

        foreach (var item in next.Items)
        {
            if (!request.Includes(item.Id)) continue;
            items.Add(item);
            if (!previous.Remove(Key(item), out var old) || old.IsMissing)
            {
                if (!first) Record(item, ("Обнаружено " + item.Version).TrimEnd());
                continue;
            }
            if (old.Version != item.Version && old.Version.Length > 0 && item.Version.Length > 0)
                Record(item, $"Версия изменилась с {old.Version} на {item.Version}.");
            if (old.IsActive != item.IsActive)
                Record(item, item.IsActive ? "Стала активной в PATH." : "Больше не активна в PATH.");
            if (old.IsDisabled != item.IsDisabled)
                Record(item, item.IsDisabled ? "Отключён в профиле IDE." : "Снята отметка об отключении в профиле IDE.");
            if (!complete) continue;
            if (item.Id == "dotnet:hosts" && old.Notes.FirstOrDefault() != item.Notes.FirstOrDefault())
                Record(item, "Изменился список SDK. " + item.Notes.FirstOrDefault());
            if (!old.Problems.Order().SequenceEqual(item.Problems.Order()))
                Record(item, item.Problems.Length == 0 ? "Предупреждения сняты." : "Изменились предупреждения · " + item.Problems.Length);
        }

        foreach (var item in previous.Values)
        {
            if (!request.Includes(item.Id))
            {
                items.Add(item);
                continue;
            }
            if (!complete)
            {
                items.Add(item with { IsStale = true, Target = null });
                continue;
            }
            if (!item.IsMissing) Record(item, item.Group == ComponentGroup.Diagnostics ? "Больше не обнаружено." : "Установка больше не найдена.");
            if (watched.ContainsKey(item.Id) && !next.Items.Any(x => x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase)))
                items.Add(item with
                {
                    CheckedAt = next.CheckedAt,
                    IsMissing = true,
                    IsStale = false,
                    Target = null,
                    IsActive = false,
                    Command = "",
                    Guidance = "",
                    Available = "",
                    Comparison = VersionComparison.None,
                    Problems = [],
                    Notes = ["Последние известные сведения. При повторной проверке запись не найдена."],
                });
        }

        if (complete)
        {
            var known = items.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, name) in watched)
                if (request.Includes(id) && !known.Contains(id)) items.Add(DiscoveredComponent.Unseen(id, name, next.CheckedAt));
        }
        return new(Guid.NewGuid(), new(next.CheckedAt, items.ToArray(), next.Issues), [.. changes, .. Changes]);
    }
}
