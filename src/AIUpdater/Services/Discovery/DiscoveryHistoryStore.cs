using AIUpdater.Bootstrap;
using AIUpdater.Models.Discovery;
using System.IO;
using System.Text.Json;

namespace AIUpdater.Services.Discovery;

public sealed class DiscoveryHistoryStore(AppPaths paths)
{
    private readonly string _file = paths.DiscoveryFile;
    private readonly string _backup = paths.DiscoveryFile + ".bak";

    public (DiscoveryHistory History, string Notice) Load()
    {
        var current = Read(_file);
        if (current != null) return (current, "");
        if (Read(_backup) is { } copy)
            return (copy, "Загружена предыдущая копия истории. Повторите проверку, чтобы получить текущие сведения.");
        return (DiscoveryHistory.Empty, File.Exists(_file) || File.Exists(_backup)
            ? "Не удалось прочитать историю. Повреждённые файлы будут сохранены отдельно." : "");
    }

    private static DiscoveryHistory? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var history = JsonSerializer.Deserialize<DiscoveryHistory>(stream);
            if (history is not { Snapshot.Items: not null, Snapshot.Issues: not null, Changes: not null } ||
                history.Revision == Guid.Empty || history.Snapshot.CheckedAt == default) return null;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in history.Snapshot.Items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name) ||
                    item.Version == null || item.Location == null || item.Source == null || item.Command == null ||
                    item.Available == null || item.Guidance == null || !Enum.IsDefined(item.Group) ||
                    !Enum.IsDefined(item.Comparison) || !keys.Add(item.Id + "\0" + item.Location) ||
                    !Valid(item.Dependencies) || !Valid(item.Notes) || !Valid(item.Problems)) return null;
            }
            if (history.Changes.Any(x => x?.Name is null || x.Detail is null || x.Location is null || x.Id is null) ||
                history.Snapshot.Issues.Any(x => x?.Source is null || x.Message is null)) return null;
            return history;
        }
        catch (JsonException) { return null; }

        static bool Valid(string[]? values) => values != null && values.All(x => x != null);
    }

    internal DiscoveryHistory Save(DiscoverySnapshot result, DiscoveryRequest request, IReadOnlyDictionary<string, string> watched,
        CancellationToken token, DiscoveryHistory? session = null)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        using var guard = new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var previous = Read(_file);
        var current = previous != null && previous.Revision == session?.Revision ? session : previous ?? Read(_backup);
        var history = (current ?? DiscoveryHistory.Empty).Merge(result, request, watched);
        var temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, history);
                stream.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            if (File.Exists(_file))
            {
                var backup = previous != null ? _backup : _file + ".damaged-" + Guid.NewGuid().ToString("N");
                File.Replace(temp, _file, backup);
            }
            else File.Move(temp, _file);
            return history;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
