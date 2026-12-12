using AIUpdater.Models.Discovery;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class ProjectDiagnostics
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".kc", ".idea", ".vs", ".codex", ".claude", ".cache", ".nuget",
        ".gradle", ".next", ".yarn", ".angular", ".worktrees", "__pycache__", "node_modules", "vendor",
        "target", "obj", "bin", "Library", "PackagesCache", "dist", "artifacts", "coverage", "cache", "out",
        "build-output", "publish", "backups", "backup", "worktrees", "Temp",
    };
    private static readonly HashSet<string> Configs = new(StringComparer.OrdinalIgnoreCase)
    {
        "global.json", ".nvmrc", ".node-version", "package.json", "pyvenv.cfg", ".python-version",
        ".java-version", "go.mod", "rust-toolchain.toml", "rust-toolchain",
    };

    internal static void Collect(DiscoveryCollector data)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        foreach (var root in data.Request.ProjectRoots)
        {
            if (!DiscoveryMachine.LocalPath(root) || !Directory.Exists(root))
            {
                data.Issues.Add(new("Проекты", "Папка проекта недоступна · " + root));
                continue;
            }
            pending.Push(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
        }
        while (pending.TryPop(out var folder))
        {
            data.Token.ThrowIfCancellationRequested();
            if (!seen.Add(folder)) continue;
            data.TryRead("Проекты", () =>
            {
                var current = new DirectoryInfo(folder);
                if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
                var environment = Path.Combine(folder, "pyvenv.cfg");
                if (File.Exists(environment))
                {
                    if (!File.GetAttributes(environment).HasFlag(FileAttributes.ReparsePoint))
                        PythonSource.LinkEnvironment(data, environment, folder);
                    return;
                }
                foreach (var entry in current.EnumerateFileSystemInfos())
                {
                    data.Token.ThrowIfCancellationRequested();
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (entry is DirectoryInfo)
                    {
                        if (!Excluded.Contains(entry.Name) && !entry.Name.StartsWith(".archive", StringComparison.OrdinalIgnoreCase))
                            pending.Push(entry.FullName);
                    }
                    else if (Configs.Contains(entry.Name))
                        data.TryRead("Проекты · " + entry.Name, () => CheckFile(data, entry.FullName));
                }
            });
        }
    }

    private static void CheckFile(DiscoveryCollector data, string file)
    {
        var name = Path.GetFileName(file).ToLowerInvariant();
        switch (name)
        {
            case "global.json":
                CheckSdk(data, file);
                break;
            case ".nvmrc":
            case ".node-version":
                Match(data, file, "Node.js", FirstLine(file), "node:");
                break;
            case "package.json":
                var package = ReadObject(file);
                if (package.TryGetProperty("engines", out var engines))
                    Match(data, file, "Node.js", DiscoveryCollector.Text(engines, "node"), "node:");
                break;
            case ".python-version":
                Match(data, file, "Python", FirstLine(file), "python:");
                break;
            case ".java-version":
                Match(data, file, "Java", FirstLine(file), "app:jdk-");
                break;
            case "go.mod":
                var version = File.ReadLines(file).Select(line => Regex.Match(line, @"^go\s+([0-9.]+)(?:\s|$)"))
                    .FirstOrDefault(candidate => candidate.Success)?.Groups[1].Value;
                if (version != null) Match(data, file, "Go", ">=" + version, "app:go");
                break;
            case "rust-toolchain.toml":
            case "rust-toolchain":
                var channel = name == "rust-toolchain" ? FirstLine(file) : "";
                if (channel == "" || channel.StartsWith('['))
                    channel = DiscoveryCollector.TomlValue(file, "toolchain", "channel") as string ?? "";
                if (Regex.IsMatch(channel, @"^(?:stable|beta|nightly(?:-\d{4}-\d{2}-\d{2})?|\d+\.\d+(?:\.\d+)?)\z"))
                    Match(data, file, "Rust", channel, "rust:");
                break;
        }
    }

    private static JsonElement ReadObject(string file)
    {
        using var stream = File.OpenRead(file);
        using var document = JsonDocument.Parse(stream, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        return document.RootElement.Clone();
    }

    private static string FirstLine(string file) =>
        File.ReadLines(file).Select(line => line.Split('#')[0].Trim()).FirstOrDefault(line => line.Length > 0) ?? "";

    private static void Match(DiscoveryCollector data, string file, string name, string requirement, string prefix)
    {
        if (requirement == "") return;
        var relevant = data.Items.Where(item => item.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        bool? Fits(DiscoveredComponent item, string version) => prefix == "rust:"
            ? item.Id.StartsWith(prefix + requirement + "-", StringComparison.OrdinalIgnoreCase)
            : VersionRequirement.Matches(version, requirement);
        if (prefix != "rust:" && VersionRequirement.Matches("0.0.0", requirement) is null)
        {
            data.Issues.Add(new(name, "Проверьте нестандартное требование вручную · " + file));
            return;
        }
        var active = relevant.FirstOrDefault(item => item.IsActive);
        var matches = relevant.Where(item => File.Exists(item.Location) && Fits(item, item.Version) == true).ToArray();
        foreach (var item in matches)
        {
            Link(data, item, file, requirement);
            if (item.Comparison == VersionComparison.Update && Fits(item, item.Available) == false)
                Warn(data, item.Id, item.Location, $"Выпуск {item.Available} не подходит. Требуется {requirement} · {file}");
        }
        var alternate = matches.FirstOrDefault();
        if (active == null || Fits(active, active.Version) != true)
        {
            var reason = active == null ? $"Требуется {requirement}. Активная версия не определена."
                : $"Требуется {requirement}. По умолчанию выбрана {active.Version}.";
            Conflict(data, file, name, active, alternate, reason);
        }
    }

    private static void CheckSdk(DiscoveryCollector data, string file)
    {
        var config = ReadObject(file);
        if (!config.TryGetProperty("sdk", out var sdk) || sdk.ValueKind != JsonValueKind.Object) return;
        var requested = DiscoveryCollector.Text(sdk, "version");
        if (requested == "") return;
        var roll = DiscoveryCollector.Text(sdk, "rollForward").ToLowerInvariant();
        if (sdk.TryGetProperty("paths", out _) || roll is not ("disable" or "" or "patch" or "latestpatch" or
                "feature" or "latestfeature" or "minor" or "latestminor" or "major" or "latestmajor") ||
            !Version.TryParse(requested, out var version) || version.Build < 0 || version.Revision >= 0)
        {
            data.Issues.Add(new(".NET", "Проверьте выбор SDK из папки проекта через dotnet --version · " + file));
            return;
        }
        bool Satisfies(string value)
        {
            if (value == requested) return true;
            if (roll == "disable" || !Version.TryParse(value, out var installed) || installed < version) return false;
            if (roll is "major" or "latestmajor") return true;
            if (installed.Major != version.Major) return false;
            if (roll is "minor" or "latestminor") return true;
            if (installed.Minor != version.Minor) return false;
            return roll is "feature" or "latestfeature" || installed.Build / 100 == version.Build / 100;
        }
        bool Supports(DiscoveredComponent host) => host.SdkVersions.Any(Satisfies);
        var hosts = data.Items.Where(item => item.Id == "dotnet:hosts").ToArray();
        var active = hosts.FirstOrDefault(host => host.IsActive);
        var matches = hosts.Where(Supports).ToArray();
        foreach (var host in matches) Link(data, host, file, requested);
        if (active != null && Supports(active)) return;
        var reason = roll == "disable"
            ? $"Основной хост не содержит требуемый SDK {requested}."
            : $"В основном хосте нет стабильного SDK, подходящего для {requested} по правилам global.json.";
        Conflict(data, file, ".NET SDK", active, matches.FirstOrDefault(), reason);
    }

    private static void Link(DiscoveryCollector data, DiscoveredComponent item, string file, string version)
    {
        var index = data.Items.IndexOf(item);
        data.Items[index] = item with { Dependencies = [.. item.Dependencies, file + " · " + version] };
    }

    private static void Warn(DiscoveryCollector data, string id, string location, string warning)
    {
        var index = data.Items.FindIndex(item => item.Id == id && item.Location == location);
        if (index >= 0)
            data.Items[index] = data.Items[index] with { Problems = [.. data.Items[index].Problems, warning], Target = null };
    }

    private static void Conflict(DiscoveryCollector data, string file, string name,
        DiscoveredComponent? active, DiscoveredComponent? alternate, string reason)
    {
        var solution = alternate == null ? "Подходящая установка не найдена среди проверенных."
            : "Подходящий путь · " + alternate.Location;
        var hint = alternate is { Version.Length: > 0 } ? $"Подходит установленная версия {alternate.Version}." : solution;
        if (active != null) Warn(data, active.Id, active.Location, $"{reason} {hint} · {file}");
        var project = Path.GetFileName(Path.GetDirectoryName(file));
        data.Items.Add(new("project:" + file, name + " · " + project, ComponentGroup.Diagnostics,
            active?.Version ?? "", file, "Требования проекта")
        {
            Problems = [reason],
            Notes = [solution],
            Dependencies = active == null ? [] : ["По умолчанию · " + active.Location],
            Guidance = "Проверьте выбор версии в папке проекта. Автоматического переключения нет.",
        });
    }
}
