using AIUpdater.Bootstrap;
using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;
using KeepShell.Bootstrap;
using System.IO;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckDiscoveryHistory(string output)
    {
        var path = Path.Combine(output, "history-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(path, path);
        var store = new DiscoveryHistoryStore(paths);
        var now = new DateTimeOffset(2026, 12, 12, 12, 00, 00, TimeSpan.Zero);
        var first = new DiscoveredComponent("app:uv", "uv", ComponentGroup.Environment, "0.13.6", Path.Combine(path, "uv.exe"), "WinGet")
        {
            CheckedAt = now,
            Target = new("astral-sh.uv", "user", "0.13.6", "0.13.15", Path.Combine(path, "uv.exe"), "fixture"),
        };
        var other = first with { Id = "app:nvm", Name = "NVM", Version = "2.0.1", Target = null };
        var watched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [first.Id] = first.Name };
        var request = new DiscoveryRequest([first.Id], []);
        var all = new DiscoveryRequest(null, []);
        Check(store.Load().History == DiscoveryHistory.Empty && !File.Exists(paths.DiscoveryFile), "Loading an empty history wrote data");
        var initial = store.Save(new(now, [first, other], []), all, watched, default);
        Check(initial.Changes.Length == 0 && initial.Snapshot.Items[0].Target != null &&
            store.Load().History.Snapshot.Items.All(item => item.Target == null), "The initial snapshot fabricated changes or restored actions");
        var updated = first with { Version = "0.13.15", Target = null, CheckedAt = now.AddMinutes(1) };
        var fresh = store.Save(new(now.AddMinutes(1), [updated], []), request, watched, default);
        Check(fresh.Snapshot.Items.Length == 2 && fresh.Snapshot.Items.Single(x => x.Id == other.Id).CheckedAt == now &&
            fresh.Changes is [{ Detail: "Версия изменилась с 0.13.6 на 0.13.15." }], "A monitored scan changed unrelated rows or lost the upgrade");
        var incomplete = store.Save(new(now.AddMinutes(2), [], [new("WinGet", "Unavailable")]), request, watched, default);
        Check(incomplete.Changes.Length == 1 && incomplete.Snapshot.Items.Single(x => x.Id == first.Id) is { IsStale: true, IsMissing: false, Target: null },
            "An inaccessible source fabricated an uninstall");
        var gone = store.Save(new(now.AddMinutes(3), [], []), request, watched, default);
        Check(gone.Changes.Length == 2 && gone.Snapshot.Items.Single(x => x.Id == first.Id).IsMissing &&
            gone.Snapshot.Items.Single(x => x.Id == other.Id).CheckedAt == now, "An actual disappearance was lost");
        var repeated = store.Save(new(now.AddMinutes(4), [], []), request, watched, default);
        Check(repeated.Changes.Length == 2, "Unchanged disappearance flooded history");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { store.Save(new(now, [], []), all, watched, cts.Token); throw new Exception("Cancelled write succeeded"); }
        catch (OperationCanceledException) { }
        Check(store.Load().History.Revision == repeated.Revision, "Cancellation changed the last good revision");
        File.WriteAllText(paths.DiscoveryFile, """{"Revision":null}""");
        var recovered = store.Load();
        Check(recovered.History.Revision == gone.Revision && recovered.Notice != "", "Corrupt history did not use the last valid backup");
        var restored = store.Save(new(now.AddMinutes(5), [updated, other], []), all, watched, default);
        Check(store.Load().History.Revision == restored.Revision &&
            Directory.GetFiles(Path.GetDirectoryName(paths.DiscoveryFile)!, "*.damaged-*").Length == 1 &&
            restored.Changes.Length == 3 && !restored.Snapshot.Items.Any(item => item.IsMissing), "Recovery discarded evidence or did not record the reappearance");
        using (var locked = File.Open(paths.DiscoveryFile + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { store.Save(new(now, [], []), all, watched, default); throw new Exception("Concurrent write succeeded"); }
            catch (IOException) { }
        }
        Check(store.Load().History.Revision == restored.Revision, "A competing writer destroyed history");

        ISettingsStore settings = new SettingsStore(paths.SettingsFile);
        var preferences = DiscoveryPreferences.Load(settings, out _);
        var root = Path.Combine(path, "Тесты с пробелами", "O'Brien", "cases");
        preferences = preferences.Save(settings, new([first.Id], [root]));
        preferences.Save(settings, new([first.Id, other.Id], []));
        settings.Close();
        settings = new SettingsStore(paths.SettingsFile);
        var reload = DiscoveryPreferences.Load(settings, out var notice);
        Check(notice.Length == 0 && reload.Current.Watched.SequenceEqual([first.Id, other.Id]) &&
            reload.Previous is { Watched.Length: 1, ProjectRoots: [var folder] } && folder == root,
            "Watch state or undo selection was lost");
        settings.SetValue(SettingsKeys.DiscoverySelection,
            """{"Current":{"Watched":["cli:jules","app:uv","APP:UV","retired:google-jules"],"ProjectRoots":[]},"Previous":{"Watched":["cli:jules"],"ProjectRoots":[]}}""");
        reload = DiscoveryPreferences.Load(settings, out _);
        Check(reload.Current.Watched is ["app:uv"] && reload.Previous?.Watched.Length == 0,
            "Retired or duplicate entries were still included in a monitored scan or undo");
        settings.SetValue(SettingsKeys.DiscoverySelection, """{"Current":{"Watched":["a"],"ProjectRoots":[".."]}}""");
        Check(DiscoveryPreferences.Load(settings, out notice).Current.Watched.Length == 0 && notice.Length > 0,
            "An invalid settings record enabled an unintended project scan");
        settings.Close();
        Console.WriteLine("PASS: monitoring persistence, atomic discovery history, revisions, incomplete sources, cancellation, recovery and writer isolation");
    }
}
