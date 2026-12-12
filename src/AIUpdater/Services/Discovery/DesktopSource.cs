using AIUpdater.Models.Discovery;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class DesktopSource
{
    private sealed record Product(string Id, string Name, string Publisher, string Title, string File,
        string Package = "", string Command = "", bool CanManage = false, string Guidance = "");

    private static readonly Product[] Products =
    [
        new("lm-studio", "LM Studio", "LM Studio", @"LM Studio(?: \d.*)?", "LM Studio.exe", "ElementLabs.LMStudio", CanManage: true),
        new("opencode-desktop", "OpenCode Desktop", "OpenCode", @"OpenCode(?: \d.*)?", "OpenCode.exe", "Anomaly.OpenCode.Desktop",
            Guidance: "Сначала проверьте встроенное обновление в OpenCode Desktop. Версия CLI учитывается отдельно."),
        new("orca", "Orca", "stablyai", "Orca", "Orca.exe", "StablyAI.Orca", CanManage: true),
        new("vscode", "Visual Studio Code", "Microsoft Corporation", @"Microsoft Visual Studio Code(?: \(User\))?",
            "Code.exe", "Microsoft.VisualStudioCode", "code", true),
        new("warp", "Warp", "Denver Technologies, Inc.", "Warp", "warp.exe", "Warp.Warp", "warp", true),
        new("uv", "uv", "Astral Software Inc.", "uv", "uv.exe", "astral-sh.uv", "uv", true),
        new("go", "Go", "https://go.dev", @"Go Programming Language .+", @"bin\go.exe", "GoLang.Go", "go",
            Guidance: "Перед сменой Go проверьте требования go.mod. Используйте установщик Go."),
        new("nvm", "NVM for Windows", "Author Software Inc.", @"NVM for Windows(?: \(Current user\))?", "nvm.exe", Command: "nvm",
            Guidance: "Используйте установщик NVM. Перед сменой Node.js проверьте глобальные пакеты."),
        new("rustup", "rustup", "", "Rustup: the Rust toolchain installer", "rustup.exe", "Rustlang.Rustup", "rustup",
            Guidance: "Сам rustup и наборы инструментов Rust обновляются отдельно через rustup."),
        new("java-runtime", "Java Runtime", "Oracle Corporation", @"Java \d+ Update .+", @"bin\java.exe",
            "Oracle.JavaRuntimeEnvironment", "java", Guidance: "Используйте установщик Java с учётом разрядности приложений."),
        new("jdk", "Java JDK", "Oracle Corporation", @"Java\(TM\) SE Development Kit .+", @"bin\java.exe", Command: "java",
            Guidance: "Перед заменой JDK проверьте настройки проекта и IDE. Используйте установщик JDK."),
    ];

    internal static bool IsPackageId(string id) =>
        Products.Any(p => p.Package.Equals(id, StringComparison.OrdinalIgnoreCase)) ||
        Regex.IsMatch(id, @"^Oracle\.JDK\.[0-9]+\z", RegexOptions.IgnoreCase);

    internal static IEnumerable<DiscoveredComponent> Read(DiscoveryMachine machine, WinGetCatalog? winget, CancellationToken token)
    {
        foreach (var product in Products)
        {
            token.ThrowIfCancellationRequested();
            var matches = machine.Registrations.Where(r =>
                string.Equals(r.Publisher, product.Publisher, StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(r.Name, "^" + product.Title + @"\z", RegexOptions.IgnoreCase)).ToArray();
            var commands = product.Command == "" ? [] : machine.Resolve(product.Command).ToArray();
            var paths = new List<string>();
            foreach (var r in matches)
            {
                var file = FindExecutable(machine, product, r);
                paths.Add(file);
                var package = product.Package;
                var id = product.Id;
                if (id == "jdk" && int.TryParse(r.Version.Split('.')[0], out var major))
                {
                    id += "-" + major;
                    package = "Oracle.JDK." + major;
                }

                var catalog = winget?.Find(package) ?? [];
                var notes = new List<string>();
                var problems = new List<string>();
                var exists = File.Exists(file);
                var command = commands.FirstOrDefault() ?? "";
                var active = exists && CommandMatches(product, file, command, r.Version);
                var duplicates = catalog.Length > 1 || (product.Id == "jdk"
                    ? matches.Count(other => other.Version.Split('.')[0] == r.Version.Split('.')[0]) > 1
                    : matches.Length > 1);
                if (duplicates)
                    problems.Add("Найдено несколько установок. Выберите нужную в штатном установщике.");
                if (!exists) problems.Add("Есть запись в реестре, но не найден исполняемый файл.");
                if (r.Version.Length == 0) problems.Add("Версия в реестре не указана.");
                if (command != "" && !active && product.Id is not ("jdk" or "java-runtime"))
                    problems.Add("В PATH первой найдена другая копия команды.");
                if (commands.Length > 1) notes.Add("Другие команды в PATH · " + string.Join(" · ", commands.Skip(1)));
                if (product.CanManage && commands.Skip(1).Any(other => !CommandMatches(product, file, other, r.Version)))
                    problems.Add("В PATH есть ещё одна установка этой команды.");
                var verified = exists && VerifyFile(product, r, file, problems);
                var exact = catalog.Length == 1 && catalog[0].Installed.Length > 0 &&
                    string.Equals(catalog[0].Name, Regex.Replace(r.Name.Trim(), @"\s+", " "), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(catalog[0].Installed, r.Version, StringComparison.OrdinalIgnoreCase);
                if (catalog.Length == 1 && !exact) problems.Add("WinGet не подтвердил название и версию установки.");
                if (product.Id == "opencode-desktop") CheckPending(machine, notes, problems);
                if (product.Id == "lm-studio")
                {
                    var cli = Path.Combine(machine.Profile, @".lmstudio\bin\lms.exe");
                    if (File.Exists(cli)) notes.Add("Встроенная команда lms · " + cli);
                }

                var available = exact ? catalog[0].Available : "";
                var comparison = !exact ? VersionComparison.None
                    : available == "" ? VersionComparison.Current : ComponentVersions.Compare(r.Version, available);
                if (exact && product.Id == "warp" && available != "" && IsNewerWarpBuild(r.Version, available))
                    comparison = VersionComparison.Update;
                if (comparison == VersionComparison.Ahead) problems.Add("Версия каталога старее установленной.");
                if (exact) notes.Add("WinGet · " + package);
                var manageable = product.CanManage && exact && verified && !machine.RegistryIncomplete &&
                    problems.Count == 0 && r.Scope is "machine" or "user" &&
                    comparison is VersionComparison.Update or VersionComparison.Current;
                var source = r.Scope == "user" ? "Windows · текущий пользователь" : "Windows · все пользователи";
                yield return new("app:" + id, product.Name, IsEnvironment(product) ? ComponentGroup.Environment : ComponentGroup.Applications,
                    r.Version, file, source)
                {
                    Command = command,
                    IsActive = active,
                    Available = available,
                    Comparison = comparison,
                    Notes = notes.ToArray(),
                    Problems = problems.ToArray(),
                    Guidance = product.Guidance != "" ? product.Guidance : manageable
                        ? "Управление через WinGet. Перед изменением AIUpdater повторно проверит эту установку."
                        : "Используйте встроенное обновление или параметры установленных приложений Windows.",
                    Target = manageable ? new(package, r.Scope, r.Version, available, file, r.Key) : null,
                };
            }

            if (product.Id is "jdk" or "java-runtime") continue;
            foreach (var command in commands)
            {
                if (paths.Any(file => CommandMatches(product, file, command, ""))) continue;
                var file = FromCommand(product, command);
                if (file == "" || !File.Exists(file) || paths.Any(path => DiscoveryMachine.SamePath(path, file))) continue;
                paths.Add(file);
                yield return new("app:" + product.Id, product.Name, IsEnvironment(product) ? ComponentGroup.Environment : ComponentGroup.Applications,
                    FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "", file, "Команда в PATH")
                {
                    Command = command,
                    IsActive = command == commands[0],
                    Problems = [matches.Length > 0 ? "Команда вне зарегистрированной установки." : "Источник установки не подтверждён."],
                    Guidance = "Уточните способ установки перед обновлением.",
                };
            }
        }
    }

    private static bool IsEnvironment(Product product) =>
        product.Id is "go" or "uv" or "nvm" or "rustup" or "java-runtime" or "jdk";

    private static string FindExecutable(DiscoveryMachine machine, Product product, ProgramRegistration registration)
    {
        if (registration.Directory != "") return Path.Combine(registration.Directory, product.File);
        if (registration.Icon != "" && Path.GetFileName(registration.Icon).Equals(Path.GetFileName(product.File), StringComparison.OrdinalIgnoreCase))
            return registration.Icon;
        return product.Id switch
        {
            "go" => Path.Combine(machine.Variable("GOROOT", Path.Combine(machine.Programs, "Go")), product.File),
            "rustup" => Path.Combine(machine.Variable("CARGO_HOME", Path.Combine(machine.Profile, ".cargo")), "bin", product.File),
            "lm-studio" => Path.Combine(machine.Local, "Programs", "LM Studio", product.File),
            "orca" => Path.Combine(machine.Local, "Programs", "orca", product.File),
            "opencode-desktop" => Path.Combine(machine.Local, "Programs", "@opencode-aidesktop", product.File),
            _ => "",
        };
    }

    private static string FromCommand(Product product, string command)
    {
        if (command == "") return "";
        if (product.Id is "vscode" or "warp" && command.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(command)) ?? "", product.File);
        return command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? DiscoveryMachine.PhysicalPath(command) : "";
    }

    private static bool CommandMatches(Product product, string file, string command, string version)
    {
        if (command.Length == 0 || !File.Exists(file)) return false;
        if (DiscoveryMachine.SamePath(file, FromCommand(product, command))) return true;
        return product.Id is "jdk" or "java-runtime" && version.Length > 0 &&
            FileVersionInfo.GetVersionInfo(command).ProductVersion == version &&
            string.Equals(Path.GetFileName(command), "java.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool VerifyFile(Product product, ProgramRegistration registration, string file, List<string> problems)
    {
        if (!product.CanManage) return false;
        if (product.Id == "uv")
        {
            if (registration.Key.StartsWith(product.Package + "_", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(registration.Directory).Equals(registration.Key, StringComparison.OrdinalIgnoreCase)) return true;
            problems.Add("Папка uv не совпадает с зарегистрированным пакетом WinGet.");
            return false;
        }

        var fileVersion = FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "";
        var expected = product.Id == "lm-studio" ? registration.Version.Split('+')[0] : registration.Version;
        if (ComponentVersions.Compare(fileVersion, expected) == VersionComparison.Current) return true;
        problems.Add("Версия файла и запись в реестре не совпадают.");
        return false;
    }

    private static void CheckPending(DiscoveryMachine machine, List<string> notes, List<string> problems)
    {
        var installer = Path.Combine(machine.Local, @"@opencode-aidesktop-updater\pending\opencode-desktop-win-x64.exe");
        if (!File.Exists(installer)) return;
        var version = FileVersionInfo.GetVersionInfo(installer).ProductVersion;
        notes.Add("Загруженный установщик · " + installer);
        problems.Add($"В очереди встроенного обновления есть установщик {version}. Проверьте его в OpenCode Desktop.");
    }

    private static bool IsNewerWarpBuild(string installed, string available)
    {
        const string pattern = @"^v0\.\d{4}(?:\.\d{2}){4}\.stable_\d{2}\z";
        return Regex.IsMatch(installed, pattern) && Regex.IsMatch(available, pattern) &&
            string.CompareOrdinal(available, installed) > 0;
    }
}
