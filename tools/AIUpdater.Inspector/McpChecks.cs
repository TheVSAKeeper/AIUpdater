using AIUpdater.Bootstrap;
using KeepShell.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace AIUpdater.Inspector;

internal static class McpChecks
{
    internal static async Task RunAsync(Uri endpoint, string token)
    {
        if (!endpoint.IsLoopback || string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Для проверки нужен локальный сервер с токеном.");

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        using var anonymous = await http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead);
        if (anonymous.StatusCode != HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("Сервер должен требовать токен.");

        await using var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
        }, http);
        await using var client = await McpClient.CreateAsync(transport);

        var state = await ReadAsync("get_shell_state");
        if (state.GetProperty("appName").GetString() != "AI Updater" || state.GetProperty("allowMutations").GetBoolean())
            throw new InvalidOperationException("Ожидался AI Updater в режиме чтения.");

        var navigation = await ReadAsync("navigate", new() { ["key"] = SectionKey.Settings });
        if (navigation.GetProperty("page").GetProperty("key").GetString() != SectionKey.Settings)
            throw new InvalidOperationException("Не открылась страница настроек.");

        var tree = await ReadAsync("get_view_tree");
        if (tree.GetProperty("count").GetInt32() == 0)
            throw new InvalidOperationException("Дерево элементов пусто.");

        var blocked = await client.CallToolAsync("set_appearance", new Dictionary<string, object?> { ["themeKey"] = "light" });
        var after = await ReadAsync("get_shell_state");
        if (blocked.IsError != true || after.GetProperty("theme").GetString() != state.GetProperty("theme").GetString())
            throw new InvalidOperationException("Смена темы через MCP должна быть запрещена.");

        var errors = await ReadAsync("get_binding_errors");
        if (!errors.GetProperty("available").GetBoolean() || errors.GetProperty("totalCount").GetInt32() != 0)
            throw new InvalidOperationException("Не подтверждено отсутствие ошибок привязки.");

        Console.WriteLine("Проверены авторизация, навигация, дерево элементов, запрет изменений и привязки.");

        async Task<JsonElement> ReadAsync(string tool, Dictionary<string, object?>? arguments = null)
        {
            var result = await client.CallToolAsync(tool, arguments);
            var text = string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            if (result.IsError == true || text.Contains(token, StringComparison.Ordinal))
                throw new InvalidOperationException($"Не прошла проверка ответа {tool}.");
            return JsonSerializer.Deserialize<JsonElement>(text, McpFormat.JsonOptions);
        }
    }
}
