using AIUpdater.Models.Discovery;
using System.IO;
using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;

namespace AIUpdater.Services.Discovery;

internal sealed class DiscoveryCollector(DiscoveryMachine machine, DiscoveryRequest request, CancellationToken token)
{
    internal DiscoveryMachine Machine => machine;
    internal DiscoveryRequest Request => request;
    internal CancellationToken Token => token;
    internal List<DiscoveredComponent> Items { get; } = [];
    internal List<DiscoveryIssue> Issues { get; } = [];

    internal void TryRead(string source, Action read)
    {
        token.ThrowIfCancellationRequested();
        try { read(); }
        catch (Exception ex) when (DiscoveryMachine.ReadError(ex))
        {
            Issues.Add(new(source, "Часть данных недоступна. Проверьте права доступа и формат файлов."));
        }
    }

    internal static IEnumerable<string> Directories(string root, string pattern = "*") =>
        Directory.Exists(root) ? Directory.EnumerateDirectories(root, pattern) : [];

    internal static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";

    internal static JsonElement Json(string path)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    internal static object? TomlValue(string path, params string[] keys)
    {
        object? value;
        try { value = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(path)); }
        catch (TomlException ex) { throw new InvalidDataException("Некорректный TOML.", ex); }
        foreach (var key in keys)
            if (value is not TomlTable table || !table.TryGetValue(key, out value)) return null;
        return value;
    }
}
