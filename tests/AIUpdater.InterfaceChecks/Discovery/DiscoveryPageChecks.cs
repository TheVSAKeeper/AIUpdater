using AIUpdater.Bootstrap;
using AIUpdater.Models.Discovery;
using AIUpdater.Services;
using AIUpdater.ViewModels;
using AIUpdater.ViewModels.Discovery;
using AIUpdater.Views;
using AIUpdater.Views.Discovery;
using KeepShell.Bootstrap;
using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static async Task CheckSharedDiscoveryRun(string output)
    {
        var path = Path.Combine(output, "integrated-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(path, path);
        var settings = new MemorySettings();
        var scanner = new DiscoveryFixture();
        var page = new DiscoveryViewModel(scanner, new(paths), settings, scanner, scanner, scanner, NullLogger<DiscoveryViewModel>.Instance);
        var runner = new FakeUpdaterProcessRunner();
        var execution = new UpdaterExecutionService(new FileStageResultStore(paths.ResultsFile), runner, new(), paths, new RunLogger());
        var script = WriteFixture(Path.Combine(path, "Update-Codex.ps1"), "exit 0");
        execution.ConfigurePaths(script, Path.Combine(paths.LogsDirectory, "main.log"), paths.ResultsFile);
        using var updates = new MainViewModel(execution, scanner, settings, discovery: page);
        await updates.RunUpdaterAsync(null);
        Check(scanner.Requests.Count == 0, "Discovery silently opted in");
        await page.ScanCommand.ExecuteAsync(null);
        page.Selected = page.Rows.Single(item => item.Item.Id == "app:uv");
        page.ToggleWatchCommand.Execute(null);
        var count = scanner.Requests.Count;
        await updates.CheckAllCommand.ExecuteAsync(null);
        Check(scanner.Requests.Count == count + 1 && scanner.Requests.Last().Monitored is ["app:uv"] &&
            updates.OverallStatusText.Contains("uv") && scanner.Actions.Count == 0 && !updates.LastRunHadErrors,
            "Check all did not include exactly the monitored keys");
        var stage = updates.Stages.First(x => x.Id == "Claude Code");
        await updates.RunUpdaterAsync(stage);
        await updates.RunUpdaterAsync(null, checkOnly: false, selected: [stage]);
        Check(scanner.Requests.Count == count + 1 && scanner.Actions.Count == 0 &&
            runner.Requests.All(x => x.OnlyStageId != "app:uv"), "Manual or bulk updates reached a discovered package");
        foreach (var item in updates.Stages) item.SetDisabled(true);
        var oldCount = runner.Requests.Count;
        scanner.Issues = [new("WinGet", "Unavailable")];
        await updates.CheckAllCommand.ExecuteAsync(null);
        Check(scanner.Requests.Count == count + 2 && updates.LastRunHadErrors && runner.Requests.Count == oldCount,
            "Disabled catalog suppressed monitoring or an incomplete check became success");
        scanner.Issues = [];
        scanner.Pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = updates.CheckAllCommand.ExecuteAsync(null);
        Check(page.IsBusy && updates.IsRunning && !page.ScanCommand.CanExecute(null), "Overlapping check allowed a second scan");
        await updates.StopAsync();
        await running;
        Check(!page.IsBusy && !updates.IsRunning && !updates.LastRunHadErrors && updates.OverallStatusText.Contains("остановлена"),
            "Shared stop lost the stop result");
        Console.WriteLine("PASS: check-all opt-in, update isolation, disabled catalog, incomplete status and shared cancellation");
    }

    private static void CheckDiscoveryView(VisualTestHost host, MainWindow window, ShellViewModel shell, DiscoveryFixture fixture, string output)
    {
        var page = shell.Discovery;
        Check(shell.Navigate(SectionKey.Discovery) && typeof(IView<DiscoveryViewModel>).IsAssignableFrom(typeof(DiscoveryView)),
            "Discovery is missing from shell navigation");
        host.Settle();
        Await(page.EnsureLoadedAsync());
        var view = Descendants<DiscoveryView>(window).Single();
        Check(ReferenceEquals(view.DataContext, page) && page.HasNoRows && fixture.Requests.Count == 0, "Discovery opened on a different state or started silently");
        void Frame(string name, int width, int height, double scale = 1)
        {
            window.SetCurrentValue(FrameworkElement.WidthProperty, (double)width);
            window.SetCurrentValue(FrameworkElement.HeightProperty, (double)height);
            shell.Preferences.FontScale = scale;
            host.Settle();
            Check(Descendants<ScrollViewer>(view).Where(v => v.IsVisible).All(v => v.ScrollableWidth <= 1),
                "Discovery has horizontal overflow in " + name);
            Render((FrameworkElement)window.Content, Path.Combine(output, "discovery-" + name + ".png"), width, height);
        }
        Frame("empty", 1000, 700);
        Click((Button)view.FindName("FindComponents"));
        Await(page.ScanCommand.ExecutionTask!);
        host.Settle();
        var list = (ListBox)view.FindName("ComponentList");
        Check(list.Items.Count == 10 && page.Selected?.Item.Id == "app:lm-studio", "Results did not select the first installation");
        var details = Descendants<DiscoveryDetails>(view).Single();
        Click((Button)details.FindName("ToggleWatch"));
        host.Settle();
        Check(page.WatchUpdates == 1 && shell.Selected!.BadgeCount == 1 && page.Selected!.IsWatched, "Watch badge missing");
        Frame("overview", 1200, 800);
        Check(shell.OperationCaption == page.Summary, "Discovery kept the status of the previous page");
        Click((Button)details.FindName("RemoveItem"));
        host.Settle();
        Check(shell.Modal.Current is MessageDialogViewModel && fixture.Actions.Count == 0, "Removal bypassed the shell confirmation");
        Frame("confirm", 1000, 700);
        ((MessageDialogViewModel)shell.Modal.Current!).TryAccept();
        Await(page.RemoveCommand.ExecutionTask!);
        Check(fixture.Actions.Count == 0, "Default action removed a component");
        var search = (TextBox)view.FindName("Search");
        search.SetCurrentValue(TextBox.TextProperty, "opencode/cli");
        host.Settle();
        Check(list.Items.Count == 1 && page.Selected?.Item.Id == "node:22.23.4", "Search did not follow dependency text");
        Frame("compatibility", 1000, 700);
        Frame("large", 980, 600, 1.6);
        Check(((Button)view.FindName("CompactHistory")).IsVisible &&
            ((Button)view.FindName("CompactProjects")).IsVisible, "Compact actions did not fit at large scale");
        shell.Preferences.FontScale = 1;
        page.Query = "";
        ((ComboBox)view.FindName("FilterBox")).SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, 1);
        host.Settle();
        Check(page.Rows is [{ Name: "LM Studio" }], "Watch filter did not follow selection");
        Click((Button)view.FindName("ProjectFolders"));
        host.Settle();
        Click((Button)view.FindName("AddRoot"));
        Frame("projects", 1000, 700);
        Check(page.ProjectRoots.SequenceEqual([output]), "Folder picker was not connected");
        page.RemoveProjectCommand.Execute(output);
        page.ShowCommand.Execute("inventory");
        page.Filter = page.Filters[0];
        page.Selected = page.Rows.Single(x => x.Item.Id == "app:uv");
        fixture.UvVersion = "0.13.15";
        Await(page.CheckItemCommand.ExecuteAsync(null));
        Click((Button)view.FindName("DiscoveryHistory"));
        Frame("history", 1000, 700);
        Check(page.Changes is [{ Name: "uv" }] && page.ShowHistory, "History did not reflect the selective refresh");
        page.ShowCommand.Execute("inventory");
        page.Selected = page.Rows.Single(x => x.Item.Id == "retired:google-jules");
        host.Settle();
        Check(!((Button)details.FindName("ToggleWatch")).IsVisible && !((Button)details.FindName("UpdateItem")).IsVisible,
            "Retired CLI displayed management controls");
        Frame("retired", 1000, 700);
        page.Selected = page.Rows.Single(x => x.Item.Id == "app:uv");
        page.ToggleWatchCommand.Execute(null);
        fixture.IncludeUv = false;
        Await(page.CheckItemCommand.ExecuteAsync(null));
        Check(page.Selected is { Item.IsMissing: true, CanRemove: false } && page.WatchCount == 2,
            "The missing watch allowed changes or disappeared");
        Frame("missing", 1000, 700);
        page.ToggleWatchCommand.Execute(null);
        Check(!page.Rows.Any(x => x.Item.IsMissing), "Unmonitored missing entries stayed visible");
        page.Selected = page.Rows.Single(x => x.Item.Id == "app:lm-studio");
        page.ToggleWatchCommand.Execute(null);
        var sample = fixture.FixtureItems().Single(x => x.Group == ComponentGroup.Extension);
        var python = fixture.FixtureItems().Single(x => x.Id == "python:3.12");
        fixture.Inventory = [.. fixture.FixtureItems(), python with { Version = "3.12.15", Location = python.Location + ".15" },
            .. Enumerable.Range(1, 172).Select(i => sample with
            {
                Id = $"plugin:PY:example.{i}", Name = $"Example {i:000}", Location = sample.Location + i,
                Source = "PyCharm", IsDisabled = i == 93, Notes = [],
            })];
        Await(page.ScanCommand.ExecuteAsync(null));
        host.Settle();
        page.Selected = page.Rows.First(x => x.Item.Id == python.Id);
        page.ToggleWatchCommand.Execute(null);
        Check(page.WatchCount == 1 && page.WatchUpdates == 1 && page.Rows.Count(x => x.IsWatched) == 2 &&
            page.Notice.Contains("экземпляров · 2"), "Two monitored installations duplicated the watch or badge");
        page.ToggleWatchCommand.Execute(null);
        page.Selected = page.Rows.Single(x => x.Name == "Example 093");
        Check(page.Selected.ListDetail.Contains("PyCharm") && page.Selected.ListDetail.Contains("Отключён"),
            "The plugin list did not distinguish its IDE and disabled state");
        Frame("many-plugins", 1230, 900);
        Frame("compact-plugins", 980, 600, 1.3);
        var box = list.ItemContainerGenerator.ContainerFromItem(page.Selected) as ListBoxItem;
        var origin = box?.TranslatePoint(default, list);
        Check(origin is { Y: >= 0 } && origin.Value.Y + box!.ActualHeight <= list.ActualHeight + 1,
            "The selected plugin left the viewport after resizing");
        page.Selected = page.Rows.Single(x => x.Item.Id == "app:lm-studio");
        fixture.Pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = page.ScanCommand.ExecuteAsync(null);
        host.Settle();
        Check(shell.IsBusy && !shell.Updates.CanStartRun && shell.Updates.StopCommand.CanExecute(null), "Standalone scan not integrated with global status");
        Frame("checking", 1000, 700);
        shell.Navigate(SectionKey.Updates);
        host.Settle();
        shell.Updates.StopCommand.Execute(null);
        Await(task);
        fixture.Pause = null;
        Check(!shell.IsBusy && shell.Updates.CanStartRun && page.WatchCount == 0, "Global cancellation across navigation failed");
        host.Settle();
        Console.WriteLine("PASS: discovery navigation, keyboard-safe confirmation, watch badge, folders, history, status and layout at two font scales");
    }
}
