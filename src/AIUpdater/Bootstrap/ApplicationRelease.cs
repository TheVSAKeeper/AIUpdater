using KeepShell.Updates;
using System.Reflection;
using System.Text.RegularExpressions;

namespace AIUpdater.Bootstrap;

internal static partial class ApplicationRelease
{
    internal const string Repository = "TheVSAKeeper/AIUpdater";
    internal static string VersionText { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "неизвестна";

    [GeneratedRegex(@"\A[1-9][0-9]{0,4}(?:\.[1-9][0-9]{0,4})?\z")]
    private static partial Regex NumberPattern();

    internal static bool TryParseNumber(string number, out Version version)
    {
        version = new Version(0, 0);
        return NumberPattern().IsMatch(number)
            && UpdateVersioning.TryParseTag(number.Contains('.') ? number : number + ".0", out version)
            && version.Major <= 65534 && version.Minor <= 65534;
    }

    internal static bool HasWindowsPackages(ReleaseInfo release)
    {
        var prefix = $"AIUpdater-{release.TagName}-win-x64";
        return release.FindAsset(prefix + ".zip") is { Size: > 0 }
            && release.FindAsset(prefix + "-portable.zip") is { Size: > 0 }
            && release.FindAsset("SHA256SUMS.txt") is { Size: > 0 };
    }
}
