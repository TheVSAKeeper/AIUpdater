using AIUpdater.Models.Discovery;
using System.IO;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class NodeSource
{
    internal static void Collect(DiscoveryCollector data)
    {
        var machine = data.Machine;
        var nvmHome = machine.Variable("NVM_HOME", Path.Combine(machine.Local, @"Author Software\nvm"));
        var installs = machine.NvmInstallRoot;
        if (installs == "") installs = Directory.Exists(Path.Combine(nvmHome, "installs")) ? Path.Combine(nvmHome, "installs") : nvmHome;
        var node = machine.Resolve("node").FirstOrDefault() ?? "";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shim = Path.Combine(Path.GetDirectoryName(installs) ?? nvmHome, @".shim\node.exe");
        var usesShim = DiscoveryMachine.SamePath(shim, node) && File.Exists(shim);
        foreach (var install in DiscoveryCollector.Directories(installs, "v*"))
        {
            var version = Path.GetFileName(install).TrimStart('v');
            if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+\z")) continue;
            data.TryRead("NVM", () =>
            {
                var executable = Path.Combine(install, "node.exe");
                var exists = File.Exists(executable);
                var active = exists && (DiscoveryMachine.SamePath(node, executable) ||
                    (usesShim && machine.NvmDefaultVersion == version));
                var packages = ReadPackages(data, install, seen);
                data.Items.Add(new("node:" + version, "Node.js", ComponentGroup.Interpreter, version, executable, "NVM")
                {
                    Command = node,
                    IsActive = active,
                    Dependencies = packages,
                    Notes = active && usesShim ? ["Версия NVM по умолчанию. Проект может закрепить другую."] : [],
                    Problems = exists ? [] : ["В установке NVM нет node.exe."],
                    Guidance = "Для переключения проверьте пакеты этого окружения. Обновление активной версии доступно в разделе «Обновления».",
                });
            });
        }

        foreach (var prefix in new[] { Path.Combine(machine.Roaming, "npm"), machine.Variable("npm_config_prefix", "") })
        {
            if (prefix != "") data.TryRead("npm", () => ReadPackages(data, prefix, seen));
        }
    }

    private static string[] ReadPackages(DiscoveryCollector data, string prefix, HashSet<string> seen)
    {
        if (!seen.Add(DiscoveryMachine.PhysicalPath(prefix))) return [];
        var packages = new List<string>();
        var modules = Path.Combine(prefix, "node_modules");
        foreach (var root in DiscoveryCollector.Directories(modules))
        {
            var scoped = Path.GetFileName(root).StartsWith('@');
            if (scoped && (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var path in scoped ? DiscoveryCollector.Directories(root) : [root])
            {
                data.TryRead("npm", () =>
                {
                    var name = Path.GetRelativePath(modules, path).Replace('\\', '/');
                    var link = new DirectoryInfo(path).LinkTarget;
                    if (link is not null)
                    {
                        var local = Path.IsPathFullyQualified(link) ? link : Path.GetFullPath(link, Path.GetDirectoryName(path)!);
                        if (!DiscoveryMachine.LocalPath(local) || !Directory.Exists(local))
                            data.Items.Add(new("npm-link:" + name, name, ComponentGroup.Diagnostics, "", path, "npm")
                            {
                                Problems = ["Цель ссылки недоступна."],
                                Notes = ["Назначение · " + link],
                                Guidance = "Проверьте расположение исходников перед восстановлением связи через npm link.",
                            });
                        return;
                    }

                    var manifest = Path.Combine(path, "package.json");
                    if (!File.Exists(manifest)) return;
                    var json = DiscoveryCollector.Json(manifest);
                    var version = DiscoveryCollector.Text(json, "version");
                    if (DiscoveryCollector.Text(json, "name") != name || version.Length == 0)
                    {
                        data.Issues.Add(new("npm", "Манифест пакета не подтверждает его имя и версию."));
                        return;
                    }
                    if (name != "@google/jules")
                    {
                        packages.Add(name + " " + version);
                        return;
                    }
                    data.Items.Add(new("retired:google-jules", "Jules · остаток установки", ComponentGroup.Diagnostics, version, path, "npm · @google/jules")
                    {
                        Problems = ["Google перевёл Jules в режим чтения после 11 ноября 2026 года. Дата закрытия сервиса – 31 декабря 2026 года."],
                        Guidance = "Проверьте, остались ли нужные данные. AIUpdater не запускает и не обновляет этот пакет.",
                    });
                });
            }
        }
        return packages.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
