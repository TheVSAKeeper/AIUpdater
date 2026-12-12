using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static async Task CheckDiscoveryMetadata()
    {
        var machine = Machine("C:\\fixture");
        var today = new DateOnly(2026, 12, 12);
        var responses = new Dictionary<string, string>
        {
            [DiscoveryMetadata.Hub] = """{"info":{"name":"huggingface_hub","version":"2.7.0"}}""",
            [DiscoveryMetadata.Nvm] = """{"draft":false,"prerelease":false,"tag_name":"v2.0.1"}""",
            [DiscoveryMetadata.Node] = """
                [{"version":"v20.19.4","files":["win-arm64-zip","win-x64-zip","win-x86-zip"]},
                {"version":"v20.19.5","files":["linux-x64"]},
                {"version":"v20.19.6-rc.1","files":["win-x64-zip"]},
                {"version":"v22.1.2","files":["win-x64-zip"]}]
                """,
            [DiscoveryMetadata.Schedule] = """{"v20":{"end":"2026-04-30"}}""",
            [DiscoveryMetadata.Python] = """
                [{"name":"Python 3.12.16","is_published":true,"pre_release":false},
                {"name":"Python 3.13.5","is_published":true,"pre_release":false},
                {"name":"Python 3.12.17","is_published":true,"pre_release":true},
                {"name":"Python 3.12.18","is_published":false,"pre_release":false}]
                """,
            [DiscoveryMetadata.Rust] = "[pkg.rustc]\nversion = \"1.100.1 (build 2026-11-25)\"",
            [DiscoveryMetadata.Ide] = """{"PCP":[{"version":"2027.1","type":"eap"},{"version":"2026.3.1","type":"release"}]}""",
        };
        var metadata = new DiscoveryMetadata(new StubChangelogContentFetcher(responses));
        DiscoveryCollector Fixture(string[]? watched = null)
        {
            var data = new DiscoveryCollector(machine, new(watched, []), default);
            foreach (var (id, version) in new[] { ("node:20.19.4", "20.19.4"), ("python:3.12", "3.12.14"), ("retired:google-jules", "0.1.42"),
                         ("cli:huggingface", "1.22.0"), ("app:nvm", "2.0.1"), ("rust:stable-msvc", "1.99.1"), ("rust:nightly-2025", "1.86.0-nightly"),
                         ("ide:PY", "2026.3.1") })
                data.Items.Add(new(id, id, id.StartsWith("ide:") ? ComponentGroup.Ide : ComponentGroup.Environment, version, machine.Profile, "owner"));
            return data;
        }

        var scan = Fixture();
        await metadata.EnrichAsync(scan, today);
        Check(scan.Issues.Count == 0 &&
            scan.Items.Single(x => x.Id.StartsWith("node:")) is { Comparison: VersionComparison.Current, Problems.Length: 1 } &&
            scan.Items.Single(x => x.Id.StartsWith("python:")).Available == "3.12.16" &&
            scan.Items.Single(x => x.Id == "rust:stable-msvc").Available == "1.100.1" &&
            scan.Items.Single(x => x.Id == "rust:nightly-2025").Comparison == VersionComparison.None &&
            scan.Items.Count(x => x.Comparison == VersionComparison.Update) == 3 &&
            scan.Items.Count(x => x.Comparison == VersionComparison.Current) == 3 &&
            scan.Items.Single(x => x.Id == "retired:google-jules").Comparison == VersionComparison.None,
            "An unpublished, unsupported, stale, cross-branch or incompatible release escaped the metadata filters");
        responses.Clear();
        responses.Add(DiscoveryMetadata.Hub, """{"info":{"name":"another","version":"99.0.0"}}""");
        var partial = Fixture(["app:nvm", "cli:huggingface", "retired:google-jules"]);
        await metadata.EnrichAsync(partial, today);
        Check(partial.Issues.Count == 2 && partial.Items.All(x => x.Comparison == VersionComparison.None) &&
            partial.Items.Single(x => x.Id == "cli:huggingface").Version == "1.22.0",
            "A different package or failed source replaced an installation, or monitoring contacted an unrelated source");
        Console.WriteLine("PASS: optional metadata sources, stable channels, EOL, pinned branches, unavailable metadata and selected scope");
    }
}
