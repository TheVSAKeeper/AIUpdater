using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;
using System.IO;
using System.IO.Compression;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckJetBrainsDiscovery(string output)
    {
        var machine = Machine(Path.Combine(output, "jetbrains-" + Guid.NewGuid().ToString("N")));
        var rider = Path.Combine(machine.Local, @"Programs\Rider");
        const string product = """
            {"name":"JetBrains Rider","productCode":"RD","dataDirectoryName":"Rider2026.3","version":"2026.3.1",
             "buildNumber":"263.8311.205","launch":[{"os":"Windows","launcherPath":"bin/rider64.exe"}]}
            """;
        WriteFixture(Path.Combine(rider, "product-info.json"), product);
        WriteFixture(Path.Combine(rider, @"bin\rider64.exe"));
        WriteFixture(Path.Combine(rider, "install-info.txt"), "type:toolboxInstall;");
        WriteFixture(Path.Combine(machine.Local, @"Programs\another\product-info.json"), product.Replace("bin/rider64.exe", "../Rider/bin/rider64.exe"));
        var profile = Path.Combine(machine.Roaming, @"JetBrains\Rider2026.3");
        WriteFixture(Path.Combine(profile, "disabled_plugins.txt"), "com.example.ai\nTools");
        var plugins = Path.Combine(profile, "plugins");
        void Jar(string relative, string descriptor)
        {
            var file = Path.Combine(plugins, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
            using var writer = new StreamWriter(archive.CreateEntry("META-INF/plugin.xml").Open());
            writer.Write(descriptor);
        }
        Jar(@"assistant\lib\assistant.jar", "<idea-plugin><id>com.example.ai</id><name>Assistant</name><version>1.0</version></idea-plugin>");
        Jar("tools.jar", "<idea-plugin><name>Tools</name><version>2.0</version></idea-plugin>");
        Jar("damaged.jar", """<!DOCTYPE p [<!ENTITY x SYSTEM "file:///missing">]><idea-plugin><id>&x;</id></idea-plugin>""");
        WriteFixture(Path.Combine(machine.Roaming, @"JetBrains\acp-agents\installed.json"), """
            {"agents":{"one":{"agent":{"id":"codex","name":"Codex","version":"1.0.1"}},
            "two":{"agent":{"id":"copilot","name":"Copilot","version":"1.515.0"}}},"disabledAgents":["two"]}
            """);
        var registry = WriteFixture(Path.Combine(machine.Local, @"JetBrains\acp-agents\registry.json"), """
            {"agents":[{"id":"copilot","version":"1.480.0"}]}
            """);
        var data = new DiscoveryCollector(machine, new(null, []), default);
        JetBrainsSource.Collect(data);
        AcpSource.Collect(data);
        Check(data.Items.Count == 5 && data.Issues.Count == 1 && data.Items.Single(x => x.Id == "ide:RD") is { Problems.Length: 0, Dependencies.Length: 1 },
            "IDE, descriptor isolation or path containment failed");
        Check(data.Items.Single(x => x.Id == "plugin:RD:com.example.ai") is { IsDisabled: true, Source: "JetBrains Rider" } &&
            data.Items.Single(x => x.Id == "plugin:RD:Tools") is { Version: "2.0" } tools &&
            tools.Notes.Any(n => n.StartsWith("Отключён")), "JetBrains plugin state did not follow its own profile or name fallback");
        Check(data.Items.Single(x => x.Id == "acp:copilot") is { Comparison: VersionComparison.Ahead, Target: null, IsDisabled: true } copilot &&
            copilot.Notes.Any(n => n.StartsWith("Отключён")) &&
            data.Items.Single(x => x.Id == "acp:codex") is { Comparison: VersionComparison.None, Problems.Length: > 0 },
            "An absent or stale ACP entry suggested a downgrade");
        WriteFixture(registry, "[]");
        var partial = new DiscoveryCollector(machine, new(null, []), default);
        AcpSource.Collect(partial);
        Check(partial.Items.Count == 2 && partial.Issues.Count == 1 && partial.Items.All(a => a.Comparison == VersionComparison.None),
            "An invalid catalog hid installed agents");
        Console.WriteLine("PASS: JetBrains product and profile pairing, disabled plugins, untrusted descriptors, stale and incomplete ACP catalogs");
    }
}
