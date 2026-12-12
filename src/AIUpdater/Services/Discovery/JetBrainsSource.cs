using AIUpdater.Models.Discovery;
using System.IO;
using System.IO.Compression;
using System.Xml;

namespace AIUpdater.Services.Discovery;

internal static class JetBrainsSource
{
    private sealed record Plugin(string Id, string Name, string Version);
    private sealed record Ide(string Code, string Name, string Build, int Index);

    internal static void Collect(DiscoveryCollector data)
    {
        var machine = data.Machine;
        var profiles = new Dictionary<string, Ide>(StringComparer.OrdinalIgnoreCase);
        var locations = machine.Registrations.Where(entry => entry.Publisher.StartsWith("JetBrains", StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Directory).Where(DiscoveryMachine.LocalPath)
            .Concat(DiscoveryCollector.Directories(Path.Combine(machine.Local, "Programs")))
            .Concat(DiscoveryCollector.Directories(Path.Combine(machine.Programs, "JetBrains")))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var location in locations)
        {
            data.TryRead("JetBrains IDE", () =>
            {
                var info = Path.Combine(location, "product-info.json");
                if (!File.Exists(info)) return;
                var product = DiscoveryCollector.Json(info);
                var name = DiscoveryCollector.Text(product, "name");
                var code = DiscoveryCollector.Text(product, "productCode");
                var build = DiscoveryCollector.Text(product, "buildNumber");
                var version = DiscoveryCollector.Text(product, "version");
                var profile = DiscoveryCollector.Text(product, "dataDirectoryName");
                if (name == "" || code == "" || profile == "" || !product.TryGetProperty("launch", out var launch) ||
                    launch.ValueKind != System.Text.Json.JsonValueKind.Array) return;
                var relative = launch.EnumerateArray().Where(item => DiscoveryCollector.Text(item, "os") is "Windows" or "")
                    .Select(item => DiscoveryCollector.Text(item, "launcherPath")).FirstOrDefault(path => path.Length > 0) ?? "";
                if (Path.IsPathRooted(relative) || relative == "") return;
                var launcher = Path.GetFullPath(relative, location);
                if (!launcher.StartsWith(location + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
                var installInfo = Path.Combine(location, "install-info.txt");
                var managed = File.Exists(installInfo) && File.ReadLines(installInfo).Any(line => line.Contains("type:toolboxInstall;", StringComparison.Ordinal))
                    || machine.Registrations.Any(r => r.Directory.Equals(location, StringComparison.OrdinalIgnoreCase)
                        && r.Key.StartsWith("JetBrains Toolbox (", StringComparison.Ordinal));
                var ide = new Ide(code, name, build, data.Items.Count);
                profiles.TryAdd(profile, ide);
                data.Items.Add(new("ide:" + code, name, ComponentGroup.Ide, version, launcher,
                    managed ? "JetBrains · управляемая установка" : "JetBrains · product-info.json")
                {
                    Notes = ["Сборка · " + build, "Профиль · " + profile],
                    Problems = File.Exists(launcher) ? [] : ["Не найден файл запуска IDE."],
                    Guidance = "Проверьте совместимость плагинов и используйте штатное обновление JetBrains.",
                });
            });
        }

        if (!data.Request.IncludesPrefix("plugin:") && !data.Request.IncludesPrefix("ide:")) return;
        var root = Path.Combine(machine.Roaming, "JetBrains");
        foreach (var folder in DiscoveryCollector.Directories(root))
        {
            var profile = Path.GetFileName(folder);
            profiles.TryGetValue(profile, out var ide);
            if (ide != null && !data.Request.Includes("ide:" + ide.Code) && !data.Request.IncludesPrefix("plugin:" + ide.Code + ":"))
                continue;
            data.TryRead("Плагины JetBrains", () => ReadPlugins(data, folder, ide));
        }
    }

    private static void ReadPlugins(DiscoveryCollector data, string folder, Ide? ide)
    {
        var path = Path.Combine(folder, "plugins");
        if (!Directory.Exists(path)) return;
        var profile = Path.GetFileName(folder);
        var disabledPath = Path.Combine(folder, "disabled_plugins.txt");
        var disabled = File.Exists(disabledPath)
            ? File.ReadLines(disabledPath).Select(line => line.Trim()).ToHashSet(StringComparer.Ordinal) : [];
        var count = 0;
        var off = 0;
        foreach (var plugin in Directory.EnumerateFileSystemEntries(path))
        {
            data.TryRead("Плагины JetBrains", () =>
            {
                var isDirectory = Directory.Exists(plugin);
                if (!isDirectory && !plugin.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) return;
                if ((File.GetAttributes(plugin) & FileAttributes.ReparsePoint) != 0) return;
                var descriptor = ReadDescriptor(plugin, isDirectory, data.Token);
                var id = descriptor is { Id.Length: > 0 } ? descriptor.Id : descriptor?.Name ?? Path.GetFileName(plugin);
                var name = descriptor?.Name ?? Path.GetFileName(plugin);
                var issues = new List<string>();
                var notes = new List<string> { "Профиль · " + profile };
                if (descriptor == null) issues.Add("Не найдено описание плагина.");
                else notes.Add((descriptor.Id.Length > 0 ? "ID · " : "Имя вместо ID · ") + id);
                if (ide == null) issues.Add("Не найдена IDE для этого профиля.");
                var isDisabled = disabled.Contains(id);
                if (isDisabled) off++;
                notes.Add(isDisabled ? "Отключён в настройках IDE." : "Нет отметки об отключении. Загрузка плагина не проверялась.");
                count++;
                data.Items.Add(new("plugin:" + (ide?.Code ?? profile) + ":" + id, name, ComponentGroup.Extension,
                    descriptor?.Version ?? "", plugin, ide?.Name ?? profile)
                {
                    IsDisabled = isDisabled,
                    Dependencies = ide is null ? [] : [ide.Name + " · " + ide.Build],
                    Notes = notes.ToArray(),
                    Problems = issues.ToArray(),
                    Guidance = "Проверяйте обновления и совместимость через раздел Plugins в IDE.",
                });
            });
        }
        if (ide == null) return;
        var item = data.Items[ide.Index];
        data.Items[ide.Index] = item with { Dependencies = [$"Плагины профиля · {count}. Отключены · {off}."] };
    }

    private static Plugin? ReadDescriptor(string path, bool directory, CancellationToken token)
    {
        var library = Path.Combine(path, "lib");
        if (directory && !Directory.Exists(library)) return null;
        IEnumerable<string> jars = directory ? Directory.EnumerateFiles(library, "*.jar")
            .OrderBy(f => Path.GetFileNameWithoutExtension(f) != Path.GetFileName(path))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase) : [path];
        foreach (var jar in jars)
        {
            token.ThrowIfCancellationRequested();
            using var archive = ZipFile.OpenRead(jar);
            if (archive.GetEntry("META-INF/plugin.xml") is not { } entry) continue;
            using var contents = entry.Open();
            using var reader = XmlReader.Create(contents, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "idea-plugin") continue;
            var id = "";
            var name = "";
            var version = "";
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1) continue;
                if (reader.LocalName == "id") id = reader.ReadString().Trim();
                else if (reader.LocalName == "name") name = reader.ReadString().Trim();
                else if (reader.LocalName == "version") version = reader.ReadString().Trim();
                if (id.Length > 0 && name.Length > 0 && version.Length > 0) break;
            }
            if (id.Length > 0 || name.Length > 0) return new(id, name == "" ? id : name, version);
        }
        return null;
    }
}
