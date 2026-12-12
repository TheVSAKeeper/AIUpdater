using Microsoft.Win32;
using System.IO;
using System.Security;

namespace AIUpdater.Services.Discovery;

internal sealed record ProgramRegistration(
    string Name, string Publisher, string Version, string Directory, string Icon, string Scope, string Key);

internal sealed record DiscoveryMachine(
    string Profile,
    string Local,
    string Roaming,
    string Programs,
    string ProgramsX86,
    string ProcessPath,
    string UserPath,
    string SystemPath,
    IReadOnlyDictionary<string, string> Variables,
    ProgramRegistration[] Registrations,
    bool RegistryIncomplete = false)
{
    internal string NvmInstallRoot { get; init; } = "";
    internal string NvmDefaultVersion { get; init; } = "";

    internal string Variable(string name, string fallback) =>
        Variables.TryGetValue(name, out var value) && LocalPath(value) ? value : fallback;

    internal static bool LocalPath(string? path) =>
        path is { Length: >= 3 } && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        path[2] is '\\' or '/' && !path.AsSpan(2).ContainsAny(Path.GetInvalidPathChars());

    internal static string[] Paths(string value) => value.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')))
        .Where(LocalPath)
        .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
        .ToArray();

    internal IEnumerable<string> Resolve(string command) =>
        Paths(ProcessPath).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(directory => new[] { ".exe", ".cmd", ".bat", ".ps1" }
                .Select(suffix => Path.Combine(directory, command + suffix)).Where(File.Exists).Take(1));

    internal static string PhysicalPath(string path)
    {
        if (!LocalPath(path)) return "";
        FileSystemInfo file = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (file.LinkTarget is not null) return file.ResolveLinkTarget(true)?.FullName ?? path;
        var parent = Directory.GetParent(path);
        if (parent?.LinkTarget is not null && parent.ResolveLinkTarget(true) is { } target)
            return Path.Combine(target.FullName, file.Name);
        return file.FullName;
    }

    internal static bool SamePath(string first, string second) =>
        LocalPath(first) && LocalPath(second) && string.Equals(PhysicalPath(first), PhysicalPath(second), StringComparison.OrdinalIgnoreCase);

    internal static bool ConfirmedAbsent(string path)
    {
        if (!LocalPath(path) || !Directory.Exists(Path.GetPathRoot(path))) return false;
        try { File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ReadError(ex)) { }
        return false;
    }

    internal static bool ReadError(Exception exception) => exception is IOException or UnauthorizedAccessException
        or SecurityException or ArgumentException or NotSupportedException or InvalidDataException
        or System.Text.Json.JsonException or System.Xml.XmlException;

    internal static DiscoveryMachine Read(CancellationToken token)
    {
        var entries = new List<ProgramRegistration>();
        var incomplete = false;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var key in uninstall.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var item = uninstall.OpenSubKey(key);
                        if (item?.GetValue("DisplayName") is not string name) continue;
                        string Text(string field) => (item.GetValue(field) as string)?.Trim() ?? "";
                        var directory = Text("InstallLocation").Trim('"');
                        var icon = Text("DisplayIcon");
                        var comma = icon.LastIndexOf(',');
                        if (comma >= 0 && int.TryParse(icon.AsSpan(comma + 1), out _)) icon = icon[..comma];
                        icon = icon.Trim().Trim('"');
                        entries.Add(new(name.Trim(), Text("Publisher"), Text("DisplayVersion"),
                            LocalPath(directory) ? Path.TrimEndingDirectorySeparator(directory) : "",
                            LocalPath(icon) ? icon : "", hive == RegistryHive.CurrentUser ? "user" : "machine", key));
                    }
                    catch (Exception ex) when (ReadError(ex)) { incomplete = true; }
                }
            }
            catch (Exception ex) when (ReadError(ex)) { incomplete = true; }
        }

        string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        string VariableValue(string key) => Environment.GetEnvironmentVariable(key) ?? "";
        string PathValue(EnvironmentVariableTarget target) => Environment.GetEnvironmentVariable("PATH", target) ?? "";
        string[] names = ["NVM_HOME", "NVM_SYMLINK", "UV_PYTHON_INSTALL_DIR", "UV_TOOL_DIR", "UV_TOOL_BIN_DIR",
            "CARGO_HOME", "RUSTUP_HOME", "JAVA_HOME", "DOTNET_ROOT", "GOROOT", "APPDATA", "npm_config_prefix"];
        var machine = new DiscoveryMachine(Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.LocalApplicationData),
            Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.ProgramFiles),
            Folder(Environment.SpecialFolder.ProgramFilesX86), PathValue(EnvironmentVariableTarget.Process),
            PathValue(EnvironmentVariableTarget.User), PathValue(EnvironmentVariableTarget.Machine),
            names.ToDictionary(x => x, VariableValue, StringComparer.OrdinalIgnoreCase), entries.Distinct().ToArray(), incomplete);
        try
        {
            using var nvm = Registry.CurrentUser.OpenSubKey(@"Software\Author Software\Preferences\nvm");
            if (nvm?.GetValue("InstallRoot") is string installs && LocalPath(installs))
                return machine with
                {
                    NvmInstallRoot = installs,
                    NvmDefaultVersion = nvm.GetValue("Enabled") is 1 && nvm.GetValue("OperatingMode") is "shim"
                        ? nvm.GetValue("ActiveVersion") as string ?? "" : "",
                };
        }
        catch (Exception ex) when (ReadError(ex)) { return machine with { RegistryIncomplete = true }; }
        return machine;
    }
}
