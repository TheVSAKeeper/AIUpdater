using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;
using System.IO;
using System.Text.Json;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private sealed class WinGetFixture(string table) : IWinGetProcess
    {
        public string Table { get; set; } = table;
        public List<string[]> Changes { get; } = [];
        public string Run(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (arguments[0] == "list")
            {
                Check(arguments.SequenceEqual(["list", "--source", "winget", "--disable-interactivity"]), "Unscoped discovery");
                return Table;
            }
            Changes.Add(arguments.ToArray());
            return "";
        }
    }

    private static DiscoveryMachine Machine(string root) =>
        new(root, Path.Combine(root, "Local"), Path.Combine(root, "Roaming"),
            Path.Combine(root, "Programs"), Path.Combine(root, "ProgramsX86"), "", "", "", new Dictionary<string, string>(), []);

    private static string WriteFixture(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static void CheckDesktopDiscovery(string output)
    {
        var machine = Machine(Path.Combine(output, "desktop-" + Guid.NewGuid().ToString("N")));
        const string key = "astral-sh.uv_Microsoft.Winget.Source_8wekyb3d8bbwe";
        var directory = Path.Combine(machine.Local, "WinGet packages", key);
        var file = WriteFixture(Path.Combine(directory, "uv.exe"));
        var entry = new ProgramRegistration("uv", "Astral Software Inc.", "0.13.6", directory, "", "user", key);
        machine = machine with
        {
            ProcessPath = directory,
            Registrations = [entry, new("OrcaSlicer", "SoftFever", "2.3.1", "", "", "user", "other")],
        };
        const string table = "Имя  ИД   Версия   Доступно\n----------------\n";
        const string row = "uv   astral-sh.uv    0.13.6    0.13.15\n";
        var process = new WinGetFixture(table + row);
        var client = new WinGetClient(process);
        DiscoveredComponent Find() => DesktopSource.Read(machine, client.Read(default), default).Single();
        var uv = Find();
        Check(uv.IsActive && uv.Location == file && uv.Comparison == VersionComparison.Update && uv.Target != null, "Registered uv did not match WinGet");
        var target = uv.Target!;
        Check(!JsonSerializer.Serialize(uv).Contains("\"Target\"") && JsonSerializer.Deserialize<DiscoveredComponent>(JsonSerializer.Serialize(uv))?.Target is null,
            "Discovery history may not authorize changes");
        client.Change(target, false, _ => machine, default);
        client.Change(target, true, _ => machine, default);
        Check(process.Changes[0].SequenceEqual(["upgrade", "--id", "astral-sh.uv", "--exact", "--source", "winget", "--scope", "user", "--version", "0.13.15", "--disable-interactivity"]) &&
              process.Changes[1].SequenceEqual(["uninstall", "--id", "astral-sh.uv", "--exact", "--source", "winget", "--scope", "user", "--version", "0.13.6", "--disable-interactivity"]),
            "Wrong package, version, scope or source in the single-installation change");

        void ExpectRefusal(DiscoveryMachine current, WinGetTarget requested)
        {
            try
            {
                client.Change(requested, false, _ => current, default);
                throw new Exception("Stale or ambiguous WinGet change ran");
            }
            catch (InvalidOperationException) { }
            Check(process.Changes.Count == 2, "Refusal came after execution");
        }

        foreach (var incorrect in new[] { row + row, "uv astral-sh.uv < 0.13.6 0.13.15", "uv astral-sh.uv 0.13.7 0.13.15",
                     "uv astral-sh.uv 0.13.6 0.13.15…", "uv astral-sh.uv-preview 0.13.6 0.13.15", "uv astral-sh.uv 0.13.6 0.12.0",
                     "uv astral-sh.uv 0.13.6 --force", "uv astral-sh.uv 0.13.6 0.13.15 winget",
                     "Other Product astral-sh.uv 0.13.6 0.13.15", "uv Preview astral-sh.uv 0.13.6" })
        {
            process.Table = table + incorrect;
            Check(Find().Target is null, "Ambiguous WinGet row became actionable: " + incorrect);
            ExpectRefusal(machine, target);
        }

        process.Table = table + row.Replace("0.13.15", "0.13.16");
        ExpectRefusal(machine, target);
        process.Table = table + row;
        ExpectRefusal(machine, target with { Id = "Microsoft.VisualStudioCode" });
        ExpectRefusal(machine, target with { Location = file + ".old" });
        ExpectRefusal(machine with { Registrations = [entry with { Scope = "machine" }] }, target);
        ExpectRefusal(machine with { Registrations = [entry, entry with { Directory = machine.Local }] }, target);
        ExpectRefusal(machine with { RegistryIncomplete = true }, target);
        var shadow = WriteFixture(Path.Combine(machine.Profile, "second", "uv.exe"));
        var conflict = machine with { ProcessPath = Path.GetDirectoryName(shadow) + ";" + directory };
        var copies = DesktopSource.Read(conflict, client.Read(default), default).ToArray();
        Check(copies.Length == 2 && copies.Single(x => x.IsActive).Location == shadow && copies.All(x => x.Target is null),
            "Shadowed executable was treated as the active package");
        ExpectRefusal(conflict, target);
        ExpectRefusal(machine with { ProcessPath = directory + ";" + Path.GetDirectoryName(shadow) }, target);
        File.Delete(file);
        Check(Find() is { Target: null, Problems.Length: > 0 }, "Missing executable did not revoke the target");
        ExpectRefusal(machine, target);
        var catalog = WinGetCatalog.Parse(table + "LM Studio 0.4.16+2 ElementLabs.LMStudio 0.4.16+2 0.4.30+2\nWarp Warp.Warp v0.2026.01.01.00.00.stable_01");
        Check(catalog.Find("ElementLabs.LMStudio").Single().Available == "0.4.30+2" && catalog.Find("Warp.Warp").Single().Available == "",
            "WinGet version suffixes were lost");
        Check(ComponentVersions.Compare("0.4.16+2", "0.4.16+3") == VersionComparison.Update &&
            ComponentVersions.Compare("1.515.0", "1.480.0") == VersionComparison.Ahead &&
            ComponentVersions.Compare("1.0.0-rc.2", "1.0.0") == VersionComparison.None,
            "Unsupported version comparison enabled an update");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { client.Change(target, true, _ => machine, cancelled.Token); throw new Exception("WinGet ignored cancellation"); }
        catch (OperationCanceledException) { }
        Check(process.Changes.Count == 2, "Unexpected WinGet changes");
        Console.WriteLine("PASS: discovery, exact WinGet identity, version, scope, missing and shadowed files, change revalidation, cancellation");
    }
}
