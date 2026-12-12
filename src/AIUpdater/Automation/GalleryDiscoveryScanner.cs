using AIUpdater.Models.Discovery;
using AIUpdater.Services.Discovery;

namespace AIUpdater.Automation;

internal sealed class GalleryDiscoveryScanner : IDiscoveryScanner
{
    internal static DiscoveredComponent[] Examples() =>
    [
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
            Problems = ["Для проекта Client нужна Node.js 24."], Notes = ["Подходящая версия уже установлена · 24.22.2."],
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
    ];

    public Task<DiscoverySnapshot> ScanAsync(DiscoveryRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var when = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var items = Examples().Where(row => request.Includes(row.Id)).Select(row => row with { CheckedAt = when });
        return Task.FromResult(new DiscoverySnapshot(when, items.ToArray(), []));
    }

    public Task ChangeAsync(DiscoveredComponent item, bool remove, CancellationToken token) =>
        Task.FromException(new InvalidOperationException("В галерее установленные программы не меняются."));
}
