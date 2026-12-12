using AIUpdater.Models.Discovery;
using System.IO;

namespace AIUpdater.Services.Discovery;

internal static class EnvironmentDiagnostics
{
    internal static void Collect(DiscoveryCollector data)
    {
        if (data.Request.IncludesPrefix("path:"))
        {
            data.TryRead("PATH пользователя", () => ReadPath(data, data.Machine.UserPath, "user", "PATH пользователя"));
            data.TryRead("Системный PATH", () => ReadPath(data, data.Machine.SystemPath, "system", "Системный PATH"));
        }
        if (data.Request.IncludesPrefix("dotnet:") || data.Request.IncludesPrefix("project:"))
            data.TryRead(".NET", () => ReadDotNetHosts(data));
    }

    private static void ReadPath(DiscoveryCollector data, string value, string scope, string title)
    {
        var entries = DiscoveryMachine.Paths(value);
        if (entries.Length == 0) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        foreach (var path in entries)
        {
            data.Token.ThrowIfCancellationRequested();
            if (!seen.Add(path)) problems.Add("Повторяется · " + path);
            else if (!Directory.Exists(path)) problems.Add("Недоступен · " + path);
        }
        data.Items.Add(new("path:" + scope, title, ComponentGroup.Diagnostics, "", "", "Переменные среды Windows")
        {
            Notes = [$"Проверено путей к локальным каталогам · {entries.Length}."],
            Problems = problems.ToArray(),
            Guidance = "Проверьте доступность дисков и владельцев путей. Приложение не изменяет PATH.",
        });
    }

    private static void ReadDotNetHosts(DiscoveryCollector data)
    {
        var machine = data.Machine;
        var commands = machine.Resolve("dotnet").ToArray();
        var roots = new[]
        {
            Path.Combine(machine.Programs, "dotnet"), Path.Combine(machine.ProgramsX86, "dotnet"),
            Path.Combine(machine.Profile, ".dotnet"), machine.Variable("DOTNET_ROOT", ""),
        }.Concat(commands.Select(path => Path.GetDirectoryName(path) ?? "")).Where(DiscoveryMachine.LocalPath)
            .Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            data.TryRead(".NET", () =>
            {
                var host = Path.Combine(root, "dotnet.exe");
                if (!File.Exists(host)) return;
                var sdks = DiscoveryCollector.Directories(Path.Combine(root, "sdk"))
                    .Where(dir => File.Exists(Path.Combine(dir, "dotnet.dll")))
                    .Select(dir => Path.GetFileName(dir)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                var active = commands.FirstOrDefault() ?? "";
                data.Items.Add(new("dotnet:hosts", ".NET · " + (DiscoveryMachine.SamePath(active, host) ? "основной хост" : "другой хост"),
                    ComponentGroup.Environment, "", host, ".NET · каталог SDK")
                {
                    IsActive = DiscoveryMachine.SamePath(active, host),
                    Command = active,
                    Notes = [sdks.Length == 0 ? "SDK не найдены." : "SDK · " + string.Join(", ", sdks)],
                    Guidance = "Сверьте требования global.json. Для выбора хоста используйте полный путь к dotnet.exe.",
                    SdkVersions = sdks,
                });
            });
        }
    }
}
