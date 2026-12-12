using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;
using System.IO;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckProjectDiagnostics(string output)
    {
        foreach (var (version, expression, expected) in new (string, string, bool?)[]
        {
            ("22.23.4", "24", false), ("24.22.2", ">= 24", true), ("24.22.2", "24.x", true),
            ("22.23.4", "^20.19.0 || >=22.12.0", true), ("22.11.0", "^20.19.0 || >=22.12.0", false),
            ("3.12.14", "3.12", true), ("3.12.15", "3.12.14", false), ("0.3.0", "^0.2.0", false),
            ("22.23.4", ">=20 <23", true), ("22.23.4", ">=20 <22", false), ("1.26.5", "~1.26", true),
            ("24.0.0", "<=23", false), ("24.0.0", "lts/*", null), ("0.0.4", "^0.0.3", false),
        }) Check(VersionRequirement.Matches(version, expression) == expected, $"Unexpected compatibility for {version} and {expression}");

        var machine = Machine(Path.Combine(output, "projects-" + Guid.NewGuid().ToString("N")));
        var projects = Path.Combine(machine.Profile, "projects");
        var primary = Path.Combine(machine.Programs, "dotnet");
        var alternative = Path.Combine(machine.Profile, ".dotnet");
        var python = Path.Combine(machine.Roaming, @"uv\python\cpython-3.12.15-windows-x86_64-none");
        var node = Path.Combine(machine.Local, @"installs\v22.23.4");
        var npm = Path.Combine(machine.Local, @"installs\v24.22.2");
        var missing = Path.Combine(machine.Profile, "missing");
        machine = machine with
        {
            ProcessPath = primary + ";" + node,
            NvmInstallRoot = Path.GetDirectoryName(node)!,
            UserPath = primary + ";" + primary.ToUpperInvariant() + "\\;" + missing,
        };
        WriteFixture(Path.Combine(node, "node.exe"));
        WriteFixture(Path.Combine(npm, "node.exe"));
        WriteFixture(Path.Combine(primary, "dotnet.exe"));
        WriteFixture(Path.Combine(primary, @"sdk\11.0.101\dotnet.dll"));
        WriteFixture(Path.Combine(primary, @"sdk\10.0.303\dotnet.dll"));
        var personal = WriteFixture(Path.Combine(alternative, "dotnet.exe"));
        WriteFixture(Path.Combine(alternative, @"sdk\11.0.100\dotnet.dll"));
        WriteFixture(Path.Combine(python, "python.exe"));
        WriteFixture(Path.Combine(projects, @"server\global.json"), """{"sdk":{"version":"11.0.100","rollForward":"disable"}}""");
        WriteFixture(Path.Combine(projects, @"client\global.json"), """{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}""");
        WriteFixture(Path.Combine(projects, @"client\.node-version"), "24");
        WriteFixture(Path.Combine(projects, @"client\package.json"), """{"engines":{"node":">=24"}}""");
        WriteFixture(Path.Combine(projects, @"exact\.nvmrc"), "22.23.4");
        WriteFixture(Path.Combine(projects, @"rust\rust-toolchain.toml"), "[other]\nchannel='beta'\n[toolchain]\nchannel='stable'");
        WriteFixture(Path.Combine(projects, @"rust-plain\rust-toolchain"), "stable");
        WriteFixture(Path.Combine(projects, @"client\node_modules\ignored\package.json"), """{"engines":{"node":">=99"}}""");
        WriteFixture(Path.Combine(projects, @"service\.venv\pyvenv.cfg"), $"home = {python}\nversion_info = 3.12");
        WriteFixture(Path.Combine(projects, @"service\.venv\Scripts\python.exe"));
        var data = new DiscoveryCollector(machine, new(null, [projects, Path.Combine(projects, "client")]), default);
        NodeSource.Collect(data);
        PythonSource.Collect(data);
        EnvironmentDiagnostics.Collect(data);
        var compiler = WriteFixture(Path.Combine(machine.Profile, @"rust\bin\rustc.exe"));
        data.Items.Add(new("rust:stable-msvc", "Rust", ComponentGroup.Interpreter, "1.99.1", compiler, "rustup") { IsActive = true });
        var active = data.Items.FindIndex(x => x.Id == "node:22.23.4");
        data.Items[active] = data.Items[active] with { Available = "22.24.0", Comparison = VersionComparison.Update };
        ProjectDiagnostics.Collect(data);
        Check(data.Items.Single(x => x.Id == "path:user").Problems.Length == 2, "Duplicate or missing PATH folders went unnoticed");
        Check(!data.Items.Any(x => x.Id.StartsWith("environment:")), "An abbreviated Python series was treated as a different patch");
        Check(data.Items.Single(x => x.Id == "python:3.12").Dependencies.Length == 1, "Python environment lost its base interpreter");
        Check(data.Items.Single(x => x.Id == "rust:stable-msvc").Dependencies.Length == 2,
            "Plain and TOML toolchains did not select the installed Rust channel");
        Check(data.Issues.Count == 0 && data.Items.Count(x => x.Id.StartsWith("project:")) == 3 &&
            data.Items.Single(x => x.Location == personal).Dependencies.Length == 1 &&
            data.Items.Single(x => x.Location.EndsWith(@"server\global.json")).Notes.Any(n => n.Contains(personal)) &&
            !data.Items.Any(x => x.Location.EndsWith(@"client\global.json")),
            "SDK roll-forward policy, alternative host, ignored folders or overlapping roots are incorrect");
        Check(data.Items.Single(x => x.Id == "node:24.22.2").Dependencies.Length == 2 &&
            data.Items[active].Problems.Any(p => p.Contains("22.24.0") && p.Contains("22.23.4") && p.EndsWith(".nvmrc")) &&
            data.Items[active].Problems.Any(p => p.Contains(">=24") && p.Contains("24.22.2")) &&
            data.Items.Single(x => x.Id == "dotnet:hosts" && x.IsActive).Problems.Any(p => p.Contains("11.0.100") && p.Contains(personal)),
            "Alternative Node or pinned-version impact was not shown");
        Console.WriteLine("PASS: PATH, project boundaries, Node and Python constraints, SDK host alternatives and exact versus compatible versions");
    }
}
