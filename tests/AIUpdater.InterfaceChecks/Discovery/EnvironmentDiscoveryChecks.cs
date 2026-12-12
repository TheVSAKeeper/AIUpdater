using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;
using System.IO;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckEnvironmentDiscovery(string output)
    {
        var machine = Machine(Path.Combine(output, "runtimes-" + Guid.NewGuid().ToString("N")));
        var npm = Path.Combine(machine.Roaming, "npm");
        var jules = Path.Combine(npm, @"node_modules\@google\jules");
        var nvm = Path.Combine(machine.Local, "nvm");
        var node = Path.Combine(nvm, @"installs\v22.1.1");
        var uv = Path.Combine(machine.Roaming, "uv");
        var python = Path.Combine(uv, @"python\cpython-3.12.14-windows-x86_64-none");
        var hub = Path.Combine(uv, @"tools\huggingface-hub");
        var bin = Path.Combine(machine.Profile, @".local\bin");
        var cargo = Path.Combine(machine.Profile, @".cargo\bin");
        var rust = Path.Combine(machine.Profile, @".rustup\toolchains");
        machine = machine with
        {
            NvmInstallRoot = Path.Combine(nvm, "installs"),
            NvmDefaultVersion = "22.1.1",
            ProcessPath = string.Join(';', Path.Combine(nvm, ".shim"), bin, npm, cargo),
        };
        WriteFixture(Path.Combine(nvm, @".shim\node.exe"));
        WriteFixture(Path.Combine(node, "node.exe"));
        WriteFixture(Path.Combine(node, @"node_modules\@opencode\cli\package.json"), """{"name":"@opencode/cli","version":"2.4.1"}""");
        WriteFixture(Path.Combine(nvm, @"installs\v24.0.0\node.exe"));
        WriteFixture(Path.Combine(jules, "package.json"), """{"name":"@google/jules","version":"0.1.42","bin":{"jules":"./run.cjs"}}""");
        WriteFixture(Path.Combine(jules, "run.cjs"));
        WriteFixture(Path.Combine(npm, "jules.cmd"));
        var interpreter = WriteFixture(Path.Combine(python, "python.exe"));
        WriteFixture(Path.Combine(uv, @"python\cpython-3.12.15-windows-x86_64-none\python.exe"));
        WriteFixture(Path.Combine(bin, "python.exe"), new string('x', 4095) + interpreter);
        WriteFixture(Path.Combine(hub, "pyvenv.cfg"), $"home = {python}\nversion_info = 3.12.14");
        var environment = WriteFixture(Path.Combine(hub, @"Scripts\python.exe"));
        WriteFixture(Path.Combine(hub, @"Lib\site-packages\huggingface_hub-1.22.0.dist-info\METADATA"), "Name: huggingface_hub\nVersion: 1.22.0\n\nVersion: private");
        WriteFixture(Path.Combine(bin, "hf.exe"), environment);
        WriteFixture(Path.Combine(bin, "tiny-agents.exe"), environment);
        WriteFixture(Path.Combine(cargo, "rustc.exe"));
        WriteFixture(Path.Combine(rust, @"stable-x86_64-pc-windows-msvc\bin\rustc.exe"));
        WriteFixture(Path.Combine(rust, @"stable-x86_64-pc-windows-msvc\lib\rustlib\multirust-channel-manifest.toml"),
            "[pkg.rust]\nversion = \"other\"\n[pkg.rustc]\nversion = \"1.99.1 (commit 2026-10-13)\"");
        WriteFixture(Path.Combine(machine.Profile, @".rustup\settings.toml"), "default_toolchain = 'stable-x86_64-pc-windows-msvc'");
        DiscoveryCollector Collect(DiscoveryMachine source)
        {
            var data = new DiscoveryCollector(source, new(null, []), default);
            NodeSource.Collect(data);
            PythonSource.Collect(data);
            RustSource.Collect(data);
            return data;
        }

        var scan = Collect(machine);
        var items = scan.Items;
        Check(scan.Issues.Count == 0 && items.Count == 7, "Unexpected environment inventory");
        Check(items.Single(x => x.Id == "node:22.1.1") is { IsActive: true, Dependencies: ["@opencode/cli 2.4.1"] } &&
            !items.Single(x => x.Id == "node:24.0.0").IsActive, "NVM proxy selected the newest version or lost package ownership");
        Check(items.Single(x => x.Id == "retired:google-jules") is { IsActive: false, Version: "0.1.42", Group: ComponentGroup.Diagnostics, Target: null, Problems.Length: 1 },
            "Retired Jules was not limited to local diagnostics");
        Check(items.Single(x => x.Id == "cli:huggingface") is { IsActive: true, Version: "1.22.0", Problems.Length: 0 } &&
            items.Count(x => x.Location == hub) == 1, "Commands of a uv tool became separate installations");
        Check(items.Single(x => x.Version == "3.12.14") is { IsActive: true, Dependencies: ["uv tool · huggingface-hub"] } &&
            items.Single(x => x.Version == "3.12.15") is { IsActive: false, Dependencies.Length: 0 },
            "Python commands and environments attached to the wrong patch");
        Check(items.Single(x => x.Id.StartsWith("rust:")) is { Version: "1.99.1", IsActive: true }, "Rust default and build were lost");
        var metadata = new DiscoveryMetadata(new StubChangelogContentFetcher(new Dictionary<string, string>
        {
            [DiscoveryMetadata.Hub] = """{"info":{"name":"huggingface_hub","version":"2.7.0"}}""",
        }));
        foreach (var (receipt, pinned) in new[]
        {
            ("[{name='huggingface_hub', specifier='==1.22.0'}]", true),
            ("[{name='another', specifier='==2.0.0'}, {name='huggingface-hub'}]", false),
            ("[{name='huggingface-hub', specifier='>=1.0'}]", false),
        })
        {
            WriteFixture(Path.Combine(hub, "uv-receipt.toml"), "[tool]\nrequirements = " + receipt);
            var selection = new DiscoveryCollector(machine, new(["cli:huggingface"], []), default);
            PythonSource.Collect(selection);
            metadata.EnrichAsync(selection, new DateOnly(2026, 12, 12)).GetAwaiter().GetResult();
            var item = selection.Items.Single(x => x.Id == "cli:huggingface");
            Check(item.Comparison == VersionComparison.Update && item.Problems.Any(x => x.Contains("1.22.0")) == pinned,
                "The Hugging Face version pin was hidden or attributed to a different requirement");
        }
        WriteFixture(Path.Combine(hub, "uv-receipt.toml"), "[tool]\nrequirements = [");
        Check(Collect(machine).Items.Single(x => x.Id == "cli:huggingface") is { Version: "1.22.0", Problems.Length: > 0 },
            "Malformed receipt hid the installed package or its unreadable requirement");
        File.Delete(interpreter);
        WriteFixture(Path.Combine(npm, @"node_modules\corrupt\package.json"), "{");
        WriteFixture(Path.Combine(jules, "package.json"), """{"name":"@google/jules","version":"1.0.0","bin":{"jules":"../../../jules.cmd"}}""");
        scan = Collect(machine with { NvmDefaultVersion = "" });
        Check(scan.Issues.Count == 1 && scan.Items.Single(x => x.Id == "retired:google-jules") is { IsActive: false, Problems.Length: > 0 } &&
            scan.Items.Any(x => x.Group == ComponentGroup.Diagnostics && x.Location == hub) &&
            !scan.Items.Any(x => x.Id.StartsWith("node:") && x.IsActive),
            "Partial discovery masked a broken environment, escaped the package directory or inferred an active version");
        Console.WriteLine("PASS: NVM packages, retired CLI isolation, uv aliases and Python dependencies, Rust default, partial discovery");
    }
}
