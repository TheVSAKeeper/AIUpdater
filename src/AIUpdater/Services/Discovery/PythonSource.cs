using AIUpdater.Models.Discovery;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn.Model;

namespace AIUpdater.Services.Discovery;

internal static class PythonSource
{
    internal static void Collect(DiscoveryCollector data)
    {
        var machine = data.Machine;
        var store = machine.Variable("UV_PYTHON_INSTALL_DIR", Path.Combine(machine.Roaming, @"uv\python"));
        var tools = machine.Variable("UV_TOOL_DIR", Path.Combine(machine.Roaming, @"uv\tools"));
        var command = machine.Resolve("python").FirstOrDefault() ?? "";
        var versions = DiscoveryCollector.Directories(store, "cpython-*").ToArray();
        var aliases = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in versions)
        {
            data.TryRead("Python", () =>
            {
                var physical = DiscoveryMachine.PhysicalPath(directory);
                if (!aliases.TryGetValue(physical, out var names)) aliases.Add(physical, names = []);
                names.Add(directory);
            });
        }

        foreach (var (installation, names) in aliases)
        {
            data.TryRead("Python", () =>
            {
                var match = Regex.Match(Path.GetFileName(installation), @"^cpython-(\d+\.\d+\.\d+[a-z0-9]*)-");
                if (!match.Success) return;
                var version = match.Groups[1].Value;
                var file = Path.Combine(installation, "python.exe");
                var exists = File.Exists(file);
                var active = exists && (DiscoveryMachine.SamePath(command, file) ||
                    (DiscoveryMachine.SamePath(Path.GetDirectoryName(command) ?? "", Path.Combine(machine.Profile, @".local\bin"))
                        && names.Any(path => LauncherPointsTo(command, Path.Combine(path, "python.exe")))));
                var series = version[..version.LastIndexOf('.')];
                data.Items.Add(new("python:" + series, "Python " + series, ComponentGroup.Interpreter, version, file, "uv · CPython")
                {
                    Command = command,
                    IsActive = active,
                    Notes = names.Where(path => !path.Equals(installation, StringComparison.OrdinalIgnoreCase))
                        .Select(path => "Ссылка · " + path).ToArray(),
                    Problems = exists ? [] : ["Не найден python.exe. Проверьте ссылку и каталог интерпретатора."],
                    Guidance = "Управляйте этой версией через uv python. Сначала проверьте, где она используется.",
                });
            });
        }

        foreach (var item in data.Items.Where(item => item.Id.StartsWith("python:", StringComparison.Ordinal)).ToArray())
        {
            var latest = data.Items.Where(other => other.Id == item.Id && other.Problems.Length == 0 &&
                    ComponentVersions.Compare(item.Version, other.Version) == VersionComparison.Update)
                .OrderByDescending(other => Version.Parse(other.Version)).FirstOrDefault();
            if (latest != null)
                data.Items[data.Items.IndexOf(item)] = item with { Notes = [.. item.Notes, "В этой ветке уже установлена " + latest.Version + "."] };
        }

        foreach (var tool in DiscoveryCollector.Directories(tools))
        {
            data.TryRead("uv tool", () =>
            {
                if ((File.GetAttributes(tool) & FileAttributes.ReparsePoint) != 0) return;
                var name = Path.GetFileName(tool);
                var config = Path.Combine(tool, "pyvenv.cfg");
                if (File.Exists(config)) LinkEnvironment(data, config, "uv tool · " + name);
                if (name.Equals("huggingface-hub", StringComparison.OrdinalIgnoreCase)) ReadHuggingFace(data, tool);
            });
        }
    }

    private static bool LauncherPointsTo(string command, string target)
    {
        if (!File.Exists(command)) return false;
        using var stream = File.OpenRead(command);
        var bytes = Encoding.UTF8.GetBytes(target);
        var buffer = new byte[bytes.Length + 4096];
        int offset = 0, count;
        while ((count = stream.Read(buffer, offset, buffer.Length - offset)) > 0)
        {
            var span = buffer.AsSpan(0, offset + count);
            if (span.IndexOf(bytes) >= 0) return true;
            offset = Math.Min(bytes.Length - 1, span.Length);
            span[^offset..].CopyTo(buffer);
        }
        return false;
    }

    private static void ReadHuggingFace(DiscoveryCollector data, string tool)
    {
        var metadata = DiscoveryCollector.Directories(Path.Combine(tool, @"Lib\site-packages"), "huggingface_hub-*.dist-info")
            .Select(folder => Path.Combine(folder, "METADATA")).Where(File.Exists).ToArray();
        var version = "";
        if (metadata.Length == 1)
        {
            var headers = File.ReadLines(metadata[0]).TakeWhile(line => line.Length != 0).ToArray();
            if (headers.Any(line => line.Replace('_', '-').Equals("Name: huggingface-hub", StringComparison.OrdinalIgnoreCase)))
                version = headers.FirstOrDefault(line => line.StartsWith("Version: ", StringComparison.Ordinal))?[9..].Trim() ?? "";
        }
        var bin = data.Machine.Variable("UV_TOOL_BIN_DIR", Path.Combine(data.Machine.Profile, @".local\bin"));
        var wrapper = Path.Combine(bin, "hf.exe");
        var python = Path.Combine(tool, @"Scripts\python.exe");
        var command = data.Machine.Resolve("hf").FirstOrDefault() ?? "";
        var linked = File.Exists(python) && LauncherPointsTo(wrapper, python);
        var problems = new List<string>();
        if (version == "") problems.Add("Не удалось однозначно определить версию huggingface-hub.");
        if (!linked) problems.Add("Связь команды hf с окружением uv не подтверждена.");
        var copies = data.Machine.Resolve("hf").Skip(1).ToArray();
        var notes = new List<string> { "Команды · " + string.Join(", ", new[] { "hf", "huggingface-cli", "tiny-agents" }
            .Where(name => File.Exists(Path.Combine(bin, name + ".exe")))) };
        if (copies.Length > 0) notes.Add("Другие команды hf · " + string.Join(" · ", copies));
        var receipt = Path.Combine(tool, "uv-receipt.toml");
        var pin = "";
        if (File.Exists(receipt))
        {
            try { pin = ReadHubPin(receipt); }
            catch (Exception ex) when (DiscoveryMachine.ReadError(ex))
            {
                problems.Add("Не удалось проверить ограничения версии в uv-receipt.toml.");
            }
        }
        if (pin != "") notes.Add($"В параметрах uv закреплена версия {pin}.");
        data.Items.Add(new("cli:huggingface", "Hugging Face", ComponentGroup.Applications, version, tool, "uv tool · huggingface-hub")
        {
            PinnedVersion = pin,
            Command = command,
            IsActive = linked && DiscoveryMachine.SamePath(command, wrapper),
            Notes = notes.ToArray(),
            Problems = problems.ToArray(),
            Guidance = "Управляйте пакетом huggingface-hub через uv tool. Все его команды относятся к одной установке.",
        });
    }

    private static string ReadHubPin(string receipt)
    {
        if (DiscoveryCollector.TomlValue(receipt, "tool", "requirements") is not TomlArray requirements) return "";
        foreach (var requirement in requirements.OfType<TomlTable>())
        {
            if (!requirement.TryGetValue("name", out var package) || package is not string name ||
                !name.Replace('_', '-').Equals("huggingface-hub", StringComparison.OrdinalIgnoreCase) ||
                !requirement.TryGetValue("specifier", out var value) || value is not string constraint) continue;
            var match = Regex.Match(constraint, @"^\s*==\s*([0-9][0-9A-Za-z._+-]*)\s*\z");
            if (match.Success) return match.Groups[1].Value;
        }
        return "";
    }

    internal static void LinkEnvironment(DiscoveryCollector data, string config, string owner)
    {
        var home = "";
        var version = "";
        foreach (var line in File.ReadLines(config))
        {
            var fields = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (fields.Length != 2) continue;
            if (fields[0] == "home") home = fields[1];
            if (fields[0] is "version_info" or "version") version = fields[1];
        }
        var interpreter = DiscoveryMachine.LocalPath(home) ? Path.Combine(home, "python.exe") : "";
        var folder = Path.GetDirectoryName(config)!;
        var problems = new List<string>();
        if (!File.Exists(interpreter)) problems.Add("Не найден базовый Python, указанный в pyvenv.cfg.");
        if (!File.Exists(Path.Combine(folder, @"Scripts\python.exe"))) problems.Add("В окружении нет Scripts\\python.exe.");
        var index = data.Items.FindIndex(item => item.Id.StartsWith("python:", StringComparison.Ordinal) &&
            DiscoveryMachine.SamePath(interpreter, item.Location));
        if (index >= 0)
        {
            var python = data.Items[index];
            data.Items[index] = python with { Dependencies = [.. python.Dependencies, owner] };
            if (version != "" && VersionRequirement.Matches(python.Version, version) == false)
                problems.Add("Базовый интерпретатор изменился после создания окружения.");
        }
        if (problems.Count != 0)
            data.Items.Add(new("environment:" + folder, owner, ComponentGroup.Diagnostics, version, folder, "pyvenv.cfg")
            {
                Notes = ["Базовый Python · " + home],
                Problems = problems.ToArray(),
                Guidance = "Сначала проверьте интерпретатор и зависимости. Сохраните прежнее окружение до проверки нового.",
            });
    }
}
