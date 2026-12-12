using System.IO;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal sealed record WinGetEntry(string Id, string Name, string Installed, string Available)
{
    internal static bool IsVersion(string text) => Regex.IsMatch(text, @"^v?[0-9][0-9A-Za-z._+-]*\z");
}

internal sealed class WinGetCatalog
{
    private readonly List<WinGetEntry> _entries = [];

    public WinGetEntry[] Find(string id) =>
        _entries.Where(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase)).ToArray();

    public static WinGetCatalog Parse(string text)
    {
        var result = new WinGetCatalog();
        var started = false;
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!started)
            {
                started = line.Trim().StartsWith("----", StringComparison.Ordinal);
                continue;
            }

            var fields = Regex.Split(line.Trim(), @"\s+");
            for (var index = fields.Length - 2; index > 0 && index >= fields.Length - 4; index--)
            {
                if (!DesktopSource.IsPackageId(fields[index])) continue;
                var values = fields[(index + 1)..];
                var valid = values.Length is 1 or 2 && values.All(WinGetEntry.IsVersion);
                result._entries.Add(new(fields[index], string.Join(" ", fields[..index]), valid ? values[0] : "",
                    valid && values.Length == 2 ? values[1] : ""));
                break;
            }
        }

        if (!started) throw new InvalidDataException("WinGet не вернул таблицу пакетов.");
        return result;
    }
}
