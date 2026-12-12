using AIUpdater.Models.Discovery;
using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class ComponentVersions
{
    internal static VersionComparison Compare(string installed, string available)
    {
        if (string.IsNullOrWhiteSpace(installed) || string.IsNullOrWhiteSpace(available))
            return VersionComparison.None;
        if (string.Equals(installed, available, StringComparison.OrdinalIgnoreCase)) return VersionComparison.Current;
        if (!TryParse(installed, out var current) || !TryParse(available, out var latest))
            return VersionComparison.None;
        return current.CompareTo(latest) switch
        {
            < 0 => VersionComparison.Update,
            > 0 => VersionComparison.Ahead,
            _ => VersionComparison.Current,
        };
    }

    private static bool TryParse(string text, out Version version)
    {
        version = new Version();
        var value = text.TrimStart('v');
        if (!Regex.IsMatch(value, @"^\d+\.\d+(?:\.\d+)?(?:[.+]\d+)?\z") ||
            !Version.TryParse(value.Replace('+', '.'), out var parsed)) return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        return true;
    }
}
