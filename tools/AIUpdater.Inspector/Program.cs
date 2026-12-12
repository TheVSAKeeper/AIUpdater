using AIUpdater.Automation;
using AIUpdater.Bootstrap;
using AIUpdater.Services;
using AIUpdater.ViewModels;
using CommunityToolkit.Mvvm.Input;
using KeepShell.Bootstrap;
using KeepShell.Mcp;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using KeepShell.ViewModels;
using KeepShell.Views;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace AIUpdater.Inspector;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AIUpdater;component/Bootstrap/Resources.xaml"),
        });
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args is ["--gallery", .. var options])
                {
                    app.Shutdown(await GalleryHost.RunAsync(options));
                    return;
                }
                if (args is not ["--serve" or "--test", var output] || string.IsNullOrWhiteSpace(output))
                {
                    Console.Error.WriteLine("Укажите --gallery, --serve или --test и каталог для снимков.");
                    app.Shutdown(2);
                    return;
                }
                await RunMcpAsync(app, args[0] == "--test", output);
                app.Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Ошибка инспектора. {exception.Message}");
                app.Shutdown(1);
            }
        };
        return app.Run();
    }

    private static async Task RunMcpAsync(Application app, bool test, string output)
    {
        var paths = new AppPaths(Path.Combine(Path.GetFullPath(output), Guid.NewGuid().ToString("N")), AppContext.BaseDirectory);
        ISettingsStore settings = new MemorySettings();
        settings.SetValue(SettingsKeys.TranslationSelection, JsonSerializer.Serialize(new TranslationAgentSelection { Automatic = false }));
        AppThemes.Register();
        AppThemes.Apply(settings);
        using var logging = KeepShellLogging.Bootstrap(new() { LogsDirectory = paths.LogsDirectory, WriteToDebug = false });
        using var errors = BindingErrorSink.Attach();
        using var services = App.ConfigureServices(settings, logging, paths, collection =>
        {
            GalleryHost.ConfigureDemo(collection);
            collection.AddSingleton(provider => new TranslationAgentViewModel(provider.GetRequiredService<TranslationAgentSettings>())
            {
                // Выбор модели вызывает ExecuteAsync напрямую, минуя проверку доступности кнопки.
                DetectCommand = new AsyncRelayCommand(() => Task.CompletedTask, () => false),
            });
            collection.AddSingleton<IShellLauncher, InspectorLauncher>();
            collection.AddSingleton(errors);
            collection.AddKeepShellMcp<ShellViewModel>(new McpServerOptions
            {
                AppName = "AI Updater",
                AppVersion = ApplicationRelease.VersionText,
                ServerName = "AIUpdater.Inspector",
                ShotsDirectory = paths.DataDirectory,
            });
        });

        await RunAsync(app, services, test, paths, errors);
    }

    private static async Task RunAsync(Application app, IServiceProvider services, bool test, AppPaths paths, BindingErrorSink errors)
    {
        var preferences = services.GetRequiredService<McpPreferences>();
        preferences.ApplyRuntimeOverrides(enabled: true, port: 0, token: RandomNumberGenerator.GetHexString(64), allowMutations: false);
        var server = services.GetRequiredService<McpServerHost>();
        var gallery = GalleryHost.Create(services, []);
        var window = app.MainWindow = gallery.Window;
        window.Title = "AI Updater · Отладка MCP";
        var panel = new ConnectionPanel(server, preferences, services.GetRequiredService<IClipboardService>());
        ((ShellLayout)window.Content).ContentBanner = panel;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        using var visualHost = test ? VisualTestHost.Show(window, 1200, 800) : null;
        if (!test) window.Show();
        await gallery.ArrangeAsync();
        if (!test && closed.Task.IsCompleted) return;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.PropertyChanged += (_, _) =>
        {
            if (server.LastError is { Length: > 0 } error) ready.TrySetException(new InvalidOperationException(error));
            else if (server.IsRunning) ready.TrySetResult();
        };
        server.Apply();
        try
        {
            if (await Task.WhenAny(ready.Task, closed.Task) == closed.Task)
            {
                if (test) throw new InvalidOperationException("Окно закрылось до начала проверки.");
                return;
            }
            await ready.Task;
            if (test)
            {
                visualHost!.Settle();
                var screenshot = Path.Combine(paths.DataDirectory, "inspector.png");
                ViewCapture.Save(window, screenshot);
                Console.WriteLine(screenshot);
                await McpChecks.RunAsync(new Uri(server.Endpoint!), preferences.EffectiveToken);
                var agent = services.GetRequiredService<TranslationAgentViewModel>();
                if (agent.DetectCommand.CanExecute(null) || services.GetRequiredService<IShellLauncher>() is not InspectorLauncher)
                    throw new InvalidOperationException("В инспекторе разрешён запуск внешних программ.");
                await agent.DetectCommand.ExecuteAsync(null);
                if (!string.IsNullOrEmpty(agent.DetectedPath))
                    throw new InvalidOperationException("При выборе модели инспектор обратился к установленному CLI.");
                var releases = services.GetRequiredService<ApplicationUpdateViewModel>();
                await releases.CheckCommand.ExecuteAsync(null);
                if (releases.Severity != StatusSeverity.Success || releases.HasRelease)
                    throw new InvalidOperationException("Не получен демонстрационный выпуск AI Updater.");
                visualHost.Settle();
                if (errors.Count != 0) throw new InvalidOperationException(errors.Report);
            }
            else
            {
                await closed.Task;
            }
        }
        finally
        {
            await Task.Run(() => server.StopAsync());
        }
        if (test)
        {
            visualHost!.Settle();
            if (server.IsRunning) throw new InvalidOperationException("Сервер остался запущен.");
            Console.WriteLine("MCP остановлен. Снимки сохранены в " + paths.DataDirectory);
        }
    }

    private sealed class InspectorLauncher : IShellLauncher
    {
        public bool Open(string pathOrUrl) => false;
        public bool Reveal(string path) => false;
        public bool Start(string executable, params string[] arguments) => false;
    }
}
