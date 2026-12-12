using AIUpdater.Models.Discovery;
using System.ComponentModel;

namespace AIUpdater.Services.Discovery;

public interface IDiscoveryScanner
{
    Task<DiscoverySnapshot> ScanAsync(DiscoveryRequest request, CancellationToken token);
    Task ChangeAsync(DiscoveredComponent item, bool remove, CancellationToken token);
}

internal sealed class DiscoveryScanner(WinGetClient winget, DiscoveryMetadata metadata) : IDiscoveryScanner
{
    public Task<DiscoverySnapshot> ScanAsync(DiscoveryRequest request, CancellationToken token) =>
        Task.Run(() => CollectAsync(request, DiscoveryMachine.Read(token), token), token);

    internal async Task<DiscoverySnapshot> CollectAsync(DiscoveryRequest request, DiscoveryMachine machine, CancellationToken token)
    {
        var data = new DiscoveryCollector(machine, request, token);
        if (machine.RegistryIncomplete)
            data.Issues.Add(new("Windows", "Часть реестра недоступна. Управление программами через WinGet приостановлено."));
        var projectChecks = request.ProjectRoots.Length > 0 &&
            new[] { "project:", "environment:", "node:", "python:", "rust:", "app:go", "app:jdk-", "dotnet:" }.Any(request.IncludesPrefix);
        if (request.IncludesPrefix("app:") || projectChecks)
        {
            WinGetCatalog? catalog = null;
            if (request.IncludesPrefix("app:") && request.Monitored is not ["app:nvm"])
            {
                try { catalog = winget.Read(token); }
                catch (Exception ex) when (DiscoveryMachine.ReadError(ex) || ex is Win32Exception or TimeoutException)
                {
                    data.Issues.Add(new("WinGet", "Каталог недоступен. Показаны сведения из реестра и PATH."));
                }
            }
            data.TryRead("Приложения Windows", () => data.Items.AddRange(DesktopSource.Read(machine, catalog, token)));
        }
        if (projectChecks || request.IncludesPrefix("node:") || request.Includes("cli:jules") || request.IncludesPrefix("npm-link:"))
            data.TryRead("NVM и npm", () => NodeSource.Collect(data));
        if (projectChecks || request.IncludesPrefix("python:") || request.Includes("cli:huggingface") || request.IncludesPrefix("environment:"))
            data.TryRead("Python и uv", () => PythonSource.Collect(data));
        if (projectChecks || request.IncludesPrefix("rust:")) data.TryRead("Rust", () => RustSource.Collect(data));
        if (request.IncludesPrefix("ide:") || request.IncludesPrefix("plugin:"))
            data.TryRead("JetBrains", () => JetBrainsSource.Collect(data));
        if (request.IncludesPrefix("acp:")) data.TryRead("ACP", () => AcpSource.Collect(data));
        EnvironmentDiagnostics.Collect(data);
        await metadata.EnrichAsync(data, DateOnly.FromDateTime(DateTime.Today)).ConfigureAwait(false);
        if (projectChecks) ProjectDiagnostics.Collect(data);
        token.ThrowIfCancellationRequested();

        var now = DateTimeOffset.UtcNow;
        var items = new List<DiscoveredComponent>();
        foreach (var group in data.Items.Where(x => request.Includes(x.Id)).GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
        {
            var copies = group.DistinctBy(x => x.Location, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var item in copies)
            {
                var current = item with { CheckedAt = now };
                if (copies.Length > 1)
                {
                    var others = copies.Where(x => x != item).Select(x => $"Другой экземпляр · {x.Version} · {x.Location}");
                    current = current with { Notes = [.. item.Notes, .. others], Target = null };
                }
                items.Add(current);
            }
        }
        return new(now, items.ToArray(), data.Issues.Distinct().ToArray());
    }

    public Task ChangeAsync(DiscoveredComponent item, bool remove, CancellationToken token) => Task.Run(() =>
    {
        if (item.Target is null || item.IsStale || item.IsMissing)
            throw new InvalidOperationException("Сначала проверьте установку.");
        winget.Change(item.Target, remove, DiscoveryMachine.Read, token);
    }, token);
}
