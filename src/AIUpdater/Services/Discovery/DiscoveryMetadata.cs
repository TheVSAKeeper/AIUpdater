using AIUpdater.Models.Discovery;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AIUpdater.Services.Discovery;

internal sealed class DiscoveryMetadata(IChangelogContentFetcher fetcher)
{
    internal const string Hub = "https://pypi.org/pypi/huggingface-hub/json";
    internal const string Node = "https://nodejs.org/dist/index.json";
    internal const string Schedule = "https://raw.githubusercontent.com/nodejs/Release/main/schedule.json";
    internal const string Python = "https://www.python.org/api/v2/downloads/release/?is_published=true";
    internal const string Nvm = "https://api.github.com/repos/nvm-windows/nvm/releases/latest";
    internal const string Rust = "https://static.rust-lang.org/dist/channel-rust-stable.toml";
    internal const string Ide = "https://data.services.jetbrains.com/products/releases?code=RD,PY,WS,RR,IIC,IIU,GO,CL,PS,RM,DB&latest=true&type=release";

    private sealed record Source(string Name, string Url, Func<DiscoveredComponent, bool> Includes,
        Func<DiscoveredComponent, JsonElement, string> Select);

    private static readonly Source[] Sources =
    [
        new("PyPI", Hub, x => x.Id == "cli:huggingface", (_, j) =>
            j.TryGetProperty("info", out var info) && DiscoveryCollector.Text(info, "name").Replace('_', '-') == "huggingface-hub"
                ? DiscoveryCollector.Text(info, "version") : ""),
        new("NVM", Nvm, x => x.Id == "app:nvm", (_, j) =>
            j.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.False &&
            j.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.False
                ? DiscoveryCollector.Text(j, "tag_name").TrimStart('v') : ""),
        new("Node.js", Node, x => x.Id.StartsWith("node:"), NodeVersion),
        new("Поддержка Node.js", Schedule, x => x.Id.StartsWith("node:"), (item, j) =>
            j.TryGetProperty("v" + item.Version.Split('.')[0], out var series) ? DiscoveryCollector.Text(series, "end") : ""),
        new("Python.org", Python, x => x.Id.StartsWith("python:"), PythonVersion),
        new("Rust", Rust, x => x.Id.StartsWith("rust:stable-"), (_, j) =>
            RustSource.RustVersion((j.GetString() ?? "").Split('\n'))),
        new("JetBrains", Ide, x => x.Group == ComponentGroup.Ide && ProductCode(x.Id) != "", IdeVersion),
    ];

    internal async Task EnrichAsync(DiscoveryCollector data, DateOnly today)
    {
        var requests = Sources.Where(source => data.Items.Any(x => data.Request.Includes(x.Id) && source.Includes(x)))
            .Select(source => ReadAsync(source, data.Token));
        var responses = await Task.WhenAll(requests).ConfigureAwait(false);
        foreach (var (source, content) in responses)
        {
            data.Token.ThrowIfCancellationRequested();
            var incomplete = false;
            for (var index = 0; index < data.Items.Count; index++)
            {
                var item = data.Items[index];
                if (!source.Includes(item) || !data.Request.Includes(item.Id)) continue;
                try
                {
                    if (content.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException();
                    var version = source.Select(item, content);
                    if (source.Url == Schedule)
                    {
                        if (!DateOnly.TryParseExact(version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
                            throw new InvalidDataException();
                        data.Items[index] = end <= today
                            ? item with { Problems = [.. item.Problems, $"Поддержка этой ветки Node.js завершилась {end:dd.MM.yyyy}."] }
                            : item with { Notes = [.. item.Notes, $"Поддержка ветки до {end:dd.MM.yyyy}."] };
                        continue;
                    }
                    if (!WinGetEntry.IsVersion(version)) throw new InvalidDataException();
                    var note = source.Url switch
                    {
                        Python => "Последний выпуск ветки на Python.org. Наличие сборки в uv нужно проверить отдельно.",
                        Node => "Последняя стабильная сборка своей ветки для Windows.",
                        Rust => "Стабильный канал Rust.",
                        _ => "Источник версии · " + source.Name,
                    };
                    var comparison = ComponentVersions.Compare(item.Version, version);
                    data.Items[index] = item with
                    {
                        Available = version,
                        Comparison = comparison,
                        Problems = item.PinnedVersion != "" && comparison == VersionComparison.Update && item.PinnedVersion != version
                            ? [.. item.Problems, $"В uv закреплена версия {item.PinnedVersion}. Проверьте это ограничение перед переходом на {version}."]
                            : item.Problems,
                        Notes = [.. item.Notes, note],
                    };
                }
                catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or FormatException)
                {
                    incomplete = true;
                    data.Items[index] = item with { Notes = [.. item.Notes, "Источник не подтвердил данные · " + source.Name] };
                }
            }
            if (incomplete) data.Issues.Add(new(source.Name, "Не удалось получить все сведения. Установленные версии сохранены."));
        }
    }

    private async Task<(Source Source, JsonElement Content)> ReadAsync(Source source, CancellationToken token)
    {
        try
        {
            var text = await fetcher.DownloadUrlAsync(source.Url, token).ConfigureAwait(false);
            if (source.Url == Rust) return (source, JsonSerializer.SerializeToElement(text));
            using var json = JsonDocument.Parse(text);
            return (source, json.RootElement.Clone());
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or IOException or InvalidDataException or OperationCanceledException)
        {
            return (source, default);
        }
    }

    private static string NodeVersion(DiscoveredComponent item, JsonElement data)
    {
        var asset = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "win-arm64-zip",
            Architecture.X86 => "win-x86-zip",
            _ => "win-x64-zip",
        };
        var branch = item.Version.Split('.')[0] + ".";
        return Latest(data.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object &&
                row.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array &&
                files.EnumerateArray().Any(file => file.ValueKind == JsonValueKind.String && file.GetString() == asset))
            .Select(row => DiscoveryCollector.Text(row, "version").TrimStart('v')), branch);
    }

    private static string PythonVersion(DiscoveredComponent item, JsonElement data) =>
        Latest(data.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object &&
                row.TryGetProperty("is_published", out var published) && published.ValueKind == JsonValueKind.True &&
                row.TryGetProperty("pre_release", out var pre) && pre.ValueKind == JsonValueKind.False)
            .Select(row => DiscoveryCollector.Text(row, "name")).Where(name => name.StartsWith("Python ", StringComparison.Ordinal))
            .Select(name => name[7..]), item.Id["python:".Length..] + ".");

    private static string Latest(IEnumerable<string> versions, string branch) =>
        versions.Where(value => value.StartsWith(branch, StringComparison.Ordinal) &&
            Version.TryParse(value, out var version) && version.Build >= 0).Select(Version.Parse).Max()?.ToString() ?? "";

    private static string ProductCode(string id) => id switch
    {
        "ide:PY" => "PCP",
        "ide:IU" => "IIU",
        "ide:IC" => "IIC",
        "ide:DB" => "DG",
        "ide:RD" or "ide:RR" or "ide:WS" or "ide:GO" or "ide:CL" or "ide:PS" or "ide:RM" => id[4..],
        _ => "",
    };

    private static string IdeVersion(DiscoveredComponent item, JsonElement data)
    {
        if (!data.TryGetProperty(ProductCode(item.Id), out var builds) || builds.ValueKind != JsonValueKind.Array) return "";
        return builds.EnumerateArray().Where(build => DiscoveryCollector.Text(build, "type") == "release")
            .Select(build => DiscoveryCollector.Text(build, "version")).FirstOrDefault() ?? "";
    }
}
