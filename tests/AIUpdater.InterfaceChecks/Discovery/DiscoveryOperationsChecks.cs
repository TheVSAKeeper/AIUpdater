using AIUpdater.Bootstrap;
using AIUpdater.Models;
using AIUpdater.Models.Discovery;
using AIUpdater.Services;
using AIUpdater.Services.Discovery;
using AIUpdater.ViewModels.Discovery;
using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private sealed class DiscoveryFixture : IDiscoveryScanner, IFilePicker, IClipboardService, IUpdaterDialogs
    {
        public List<DiscoveryRequest> Requests { get; } = [];
        public List<(string Id, bool Removed)> Actions { get; } = [];
        public bool Confirm { get; set; }
        public string Confirmation { get; private set; } = "";
        public string? Clipboard { get; private set; }
        public string? External { get; private set; }
        public string? Folder { get; set; }
        public bool SkipChange { get; set; }
        public bool FailChange { get; set; }
        public bool FailScan { get; set; }
        public TaskCompletionSource? Pause { get; set; }
        public string UvVersion { get; set; } = "0.13.6";
        public string UvLocation { get; set; } = @"C:\Tools\uv\uv.exe";
        public bool IncludeUv { get; set; } = true;
        public DiscoveryIssue[] Issues { get; set; } = [];
        public DiscoveredComponent[]? Inventory { get; set; }

        public async Task<DiscoverySnapshot> ScanAsync(DiscoveryRequest request, CancellationToken token)
        {
            Requests.Add(request);
            if (Pause != null) await Pause.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (FailScan) throw new IOException("fixture");
            var now = DateTimeOffset.UtcNow;
            return new(now, (Inventory ?? FixtureItems()).Where(x => request.Includes(x.Id))
                .Select(x => x with { CheckedAt = now }).ToArray(), Issues);
        }

        public DiscoveredComponent[] FixtureItems()
        {
            var uv = UvLocation;
            var rows = new List<DiscoveredComponent>
            {
                new("retired:google-jules", "Jules · остаток установки", ComponentGroup.Diagnostics, "0.1.42", @"C:\Tools\npm\node_modules\@google\jules", "npm · @google/jules")
                {
                    Problems = ["Сервис в режиме чтения."],
                },
                new("app:lm-studio", "LM Studio", ComponentGroup.Applications, "0.4.16+2", @"D:\Programs\LM Studio\LM Studio.exe", "Windows · все пользователи")
                {
                    Comparison = VersionComparison.Update, Available = "0.4.30+2", Notes = ["WinGet · ElementLabs.LMStudio"],
                    Target = new("ElementLabs.LMStudio", "machine", "0.4.16+2", "0.4.30+2", @"D:\Programs\LM Studio\LM Studio.exe", "fixture"),
                    Guidance = "Управление через WinGet. Перед изменением AIUpdater повторно проверит эту установку.",
                },
                new("app:opencode-desktop", "OpenCode Desktop", ComponentGroup.Applications, "1.17.19", @"C:\Tools\OpenCode\OpenCode.exe", "Windows · текущий пользователь")
                {
                    Comparison = VersionComparison.Update, Available = "2.5.1",
                    Problems = ["Уже загружен установщик 1.17.20. Проверьте очередь встроенного обновления."],
                    Guidance = "Используйте встроенное обновление в OpenCode Desktop.",
                },
                new("node:22.23.4", "Node.js", ComponentGroup.Interpreter, "22.23.4", @"C:\Tools\nvm\installs\v22.23.4\node.exe", "NVM")
                {
                    Comparison = VersionComparison.Update, Available = "22.24.0", Command = @"C:\Tools\nvm\.nodejs\node.exe",
                    IsActive = true, Dependencies = ["@opencode/cli 2.4.1", "@deepseek-ai/dsh 0.2.2-rc.5", @"C:\Sources\Project\package.json · >=22"],
                    Problems = ["Для проекта Money нужна Node.js 24."], Notes = ["Подходящая версия уже установлена · 24.22.2."],
                    Guidance = "Проверьте глобальные пакеты перед переключением.",
                },
                new("python:3.12", "Python 3.12", ComponentGroup.Interpreter, "3.12.14", @"C:\Tools\uv\python\3.12.14\python.exe", "uv · CPython")
                {
                    Dependencies = [@"D:\Projects\analysis\.venv"], Available = "3.12.16", Comparison = VersionComparison.Update,
                    Guidance = "Сначала проверьте зависимые окружения.",
                },
                new("ide:RD", "JetBrains Rider", ComponentGroup.Ide, "2026.3.1", @"C:\Tools\Rider\bin\rider64.exe", "JetBrains") { Comparison = VersionComparison.Current },
                new("plugin:RD:ai", "AI Assistant", ComponentGroup.Extension, "263.8311.1", @"C:\Tools\Plugins\ai", "Rider")
                    { IsDisabled = true, Notes = ["Отключён в настройках IDE."] },
                new("acp:codex-acp", "Codex", ComponentGroup.Agent, "1.0.1", @"C:\Tools\JetBrains\acp-agents\installed.json", "JetBrains · ACP")
                {
                    Problems = ["Агента нет в локальном каталоге."], Guidance = "Обновите каталог в IDE.",
                },
                new("path:user", "PATH пользователя", ComponentGroup.Diagnostics, "", "", "Переменные среды Windows")
                {
                    Problems = [@"Недоступен · C:\Tools\Old", @"Повторяется · C:\Tools\bin"],
                },
            };
            if (IncludeUv) rows.Add(new("app:uv", "uv", ComponentGroup.Environment, UvVersion, uv, "Windows · текущий пользователь")
            {
                Available = "0.13.15",
                IsActive = true,
                Command = uv,
                Notes = ["WinGet · astral-sh.uv"],
                Comparison = ComponentVersions.Compare(UvVersion, "0.13.15"),
                Target = new("astral-sh.uv", "user", UvVersion, "0.13.15", uv, "fixture"),
                Guidance = "Управление через WinGet.",
            });
            return rows.ToArray();
        }

        public Task ChangeAsync(DiscoveredComponent item, bool remove, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Check(item.Target != null, "A loaded row tried to change an installation");
            Actions.Add((item.Id, remove));
            if (FailChange) throw new InvalidOperationException("Stale target");
            if (!SkipChange && item.Id == "app:uv")
            {
                IncludeUv = !remove;
                UvVersion = item.Available;
            }
            return Task.CompletedTask;
        }

        public string? PickFolder(string title, string? initialDirectory = null) => Folder;
        public string? PickFile(FileOpenRequest request) => null;
        public string? SaveFile(FileSaveRequest request) => null;
        public bool TrySetText(string? text) { Clipboard = text; return true; }
        public Task<bool> ConfirmAsync(string message, string title, string acceptText)
        {
            Confirmation = message;
            return Task.FromResult(Confirm);
        }
        public void OpenExternal(string pathOrUrl, string errorTitle) => External = pathOrUrl;
        public void OpenDotNetManager() { }
        public void OpenChangelog(UpdateStage? selectedStage) { }
        public void ShowMessage(string message, string title) { }
    }

    private static async Task CheckDiscoveryOperations(string output)
    {
        var path = Path.Combine(output, "controls-" + Guid.NewGuid().ToString("N"));
        var fixture = new DiscoveryFixture { Folder = output, UvLocation = Path.Combine(path, "uv.exe") };
        var settings = new MemorySettings();
        DiscoveryViewModel Create() => new(fixture, new(new AppPaths(path, path)), settings, fixture, fixture, fixture,
            NullLogger<DiscoveryViewModel>.Instance);
        var vm = Create();
        await vm.EnsureLoadedAsync();
        Check(!vm.HasRows && fixture.Requests.Count == 0 && !vm.CheckWatchedCommand.CanExecute(null), "Opening discovery ran an unsolicited scan");
        await vm.ScanCommand.ExecuteAsync(null);
        vm.Selected = vm.Rows.Single(x => x.Item.Id == "retired:google-jules");
        Check(!vm.ToggleWatchCommand.CanExecute(null) && !vm.CheckItemCommand.CanExecute(null) &&
            !vm.UpdateCommand.CanExecute(null) && !vm.RemoveCommand.CanExecute(null), "Retired Jules was actionable");
        vm.Query = "analysis";
        Check(vm.Rows is [{ Name: "Python 3.12" }], "Dependency search did not match a virtual environment");
        vm.Query = "";
        vm.Selected = vm.Rows.Single(x => x.Item.Id == "app:uv");
        vm.ToggleWatchCommand.Execute(null);
        vm.AddProjectCommand.Execute(null);
        vm.AddProjectCommand.Execute(null);
        Check(vm is { WatchCount: 1, WatchUpdates: 1, ProjectRoots.Length: 1 }, "Watch or project selection was duplicated");
        var missingRoot = Path.Combine(path, "no-history");
        var isolated = new MemorySettings();
        isolated.SetValue(SettingsKeys.DiscoverySelection, settings.GetStringValue(SettingsKeys.DiscoverySelection)!);
        var missing = new DiscoveryViewModel(fixture, new(new AppPaths(missingRoot, missingRoot)), isolated,
            fixture, fixture, fixture, NullLogger<DiscoveryViewModel>.Instance);
        await missing.EnsureLoadedAsync();
        Check(missing.Rows is [{ Name: "uv", IsWatched: true, CanRemove: false, Item.IsStale: true }] &&
            missing.ToggleWatchCommand.CanExecute(null), "Lost history made an active watch impossible to remove");
        fixture.IncludeUv = false;
        var missingResult = await missing.CheckMonitoredAsync(default);
        Check(missingResult.Summary.Contains("Не найдено") && missing.Rows is [{ Item.IsMissing: true, CanUpdate: false }],
            "A missing monitored installation was silently counted as an empty result");
        missing.ToggleWatchCommand.Execute(null);
        Check(missing.WatchCount == 0 && !missing.HasRows, "A removed watch with no history remained in the results");
        fixture.IncludeUv = true;
        var reloaded = Create();
        await reloaded.EnsureLoadedAsync();
        reloaded.Selected = reloaded.Rows.Single(x => x.Item.Id == "app:uv");
        Check(reloaded.Selected.IsWatched && reloaded.ProjectRoots.Length == 1 && !reloaded.UpdateCommand.CanExecute(null),
            "Restart lost selection or trusted a stored command");
        vm.Selected = vm.Rows.Single(x => x.Item.Id == "app:lm-studio");
        await vm.CheckItemCommand.ExecuteAsync(null);
        Check(vm.Rows.Single(x => x.Item.Id == "app:uv").CanUpdate,
            "Checking another component discarded a live verified WinGet target");
        await reloaded.CheckWatchedCommand.ExecuteAsync(null);
        Check(fixture.Requests.Last().Monitored is ["app:uv"] && reloaded.Rows.Length == 10 && reloaded.UpdateCommand.CanExecute(null),
            "A filtered refresh lost inventory or updated an unmonitored item");
        vm = reloaded;
        vm.CopyLocationCommand.Execute(null);
        vm.OpenManagerCommand.Execute(null);
        Check(fixture.Clipboard == vm.Selected!.Item.Location && fixture.External == "https://docs.astral.sh/uv/getting-started/installation/",
            "Path or official management action was misdirected");
        await vm.RemoveCommand.ExecuteAsync(null);
        Check(fixture.Confirmation.Contains(vm.Selected.Item.Location) && fixture.Actions.Count == 0, "Cancellation started an uninstall");
        fixture.Confirm = true;
        await vm.RestoreCommand.ExecuteAsync(null);
        Check(vm.ProjectRoots.Length == 0 && vm.WatchCount == 1, "Undo reverted the wrong selection");
        fixture.SkipChange = true;
        await vm.UpdateCommand.ExecuteAsync(null);
        Check(vm.Notice.Contains("не подтвержден") && fixture.Actions.Count == 1, "An unchanged version was reported as updated");
        fixture.FailChange = true;
        var count = fixture.Requests.Count;
        await vm.UpdateCommand.ExecuteAsync(null);
        Check(fixture.Requests.Count == count + 1 && vm.Notice.Contains("изменилась"), "Failed action skipped post-check");
        fixture.FailChange = false;
        fixture.SkipChange = false;
        await vm.UpdateCommand.ExecuteAsync(null);
        Check(vm.WatchUpdates == 0 && vm.Selected?.Item.Version == "0.13.15" && !vm.UpdateCommand.CanExecute(null),
            "Update success did not follow the observed version");
        WriteFixture(fixture.UvLocation);
        await vm.RemoveCommand.ExecuteAsync(null);
        Check(vm.Selected?.Item is { IsStale: true, IsMissing: false } && vm.Notice.Contains("не подтвержден") &&
            vm.HasIssues, "A removed registration was mistaken for a confirmed uninstall while the file still existed");
        fixture.IncludeUv = true;
        await vm.CheckItemCommand.ExecuteAsync(null);
        File.Delete(fixture.UvLocation);
        await vm.RemoveCommand.ExecuteAsync(null);
        Check(vm.Selected?.Item.IsMissing == true && !vm.RemoveCommand.CanExecute(null) && vm.Changes.Length >= 2,
            "Confirmed removal did not preserve the watch and history");
        fixture.Pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = vm.ScanCommand.ExecuteAsync(null);
        Check(vm.IsBusy && !vm.ToggleWatchCommand.CanExecute(null), "Running discovery allowed concurrent actions");
        await vm.StopAsync();
        await running;
        Check(!vm.IsBusy && vm.Notice.Contains("остановлена") && vm.WatchCount == 1, "Cancellation lost prior state");
        fixture.Pause = null;
        fixture.FailScan = true;
        await vm.ScanCommand.ExecuteAsync(null);
        Check(vm.Notice.Contains("Не удалось") && !vm.IsBusy && vm.Rows.Length > 0, "A scan failure discarded results");
        Console.WriteLine("PASS: discovery actions, opt-in and undo, stale cache, post-check, no-op update, safe cancel and unchanged failures");
    }
}
