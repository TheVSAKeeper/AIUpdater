using AIUpdater.Models.Discovery;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class RustSource
{
    internal static void Collect(DiscoveryCollector data)
    {
        var machine = data.Machine;
        var home = machine.Variable("RUSTUP_HOME", Path.Combine(machine.Profile, ".rustup"));
        var settings = Path.Combine(home, "settings.toml");
        var selected = File.Exists(settings)
            ? File.ReadLines(settings).Select(line => Regex.Match(line, "^default_toolchain\\s*=\\s*\"([^\"]+)\""))
                .FirstOrDefault(m => m.Success)?.Groups[1].Value : null;
        var command = machine.Resolve("rustc").FirstOrDefault() ?? "";
        var proxy = Path.Combine(machine.Variable("CARGO_HOME", Path.Combine(machine.Profile, ".cargo")), @"bin\rustc.exe");
        foreach (var folder in DiscoveryCollector.Directories(Path.Combine(home, "toolchains")))
        {
            data.TryRead("rustup", () =>
            {
                var name = Path.GetFileName(folder);
                var exe = Path.Combine(folder, @"bin\rustc.exe");
                var manifest = Path.Combine(folder, @"lib\rustlib\multirust-channel-manifest.toml");
                var exists = File.Exists(exe);
                var version = File.Exists(manifest) ? RustVersion(File.ReadLines(manifest)) : "";
                if (version == "" && exists) version = FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split(' ')[0] ?? "";
                data.Items.Add(new("rust:" + name, "Rust · " + name, ComponentGroup.Interpreter, version, exe, "rustup")
                {
                    Command = command,
                    IsActive = exists && (DiscoveryMachine.SamePath(command, exe) ||
                        (selected == name && DiscoveryMachine.SamePath(command, proxy))),
                    Notes = selected == name ? ["Набор по умолчанию. В проекте может быть выбран другой."] : [],
                    Problems = exists ? [] : ["В наборе нет rustc.exe."],
                    Guidance = "Управляйте этим набором через rustup. Перед заменой проверьте rust-toolchain.toml.",
                });
            });
        }
    }

    internal static string RustVersion(IEnumerable<string> lines)
    {
        var inRustc = false;
        foreach (var line in lines)
        {
            if (line.StartsWith('[')) inRustc = line.Trim() == "[pkg.rustc]";
            if (!inRustc) continue;
            var match = Regex.Match(line, "^version\\s*=\\s*\"([^\" ]+)");
            if (match.Success) return match.Groups[1].Value;
        }
        return "";
    }
}
