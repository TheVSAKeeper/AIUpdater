using System.Text.RegularExpressions;

namespace AIUpdater.Services.Discovery;

internal static class VersionRequirement
{
    internal static bool? Matches(string version, string expression)
    {
        if (!Parse(version, out var actual, out _)) return null;
        var result = false;
        expression = Regex.Replace(expression, @"([=><^~])\s+(?=\d)", "$1");
        foreach (var alternative in expression.Split("||", StringSplitOptions.TrimEntries))
        {
            if (alternative.Length == 0) return null;
            var matches = true;
            foreach (var term in Regex.Split(alternative, @"\s+"))
            {
                if (term is "*" or "x" or "X") continue;
                var match = Regex.Match(term, @"^(>=|<=|>|<|=|\^|~)?(v?[0-9]+(?:\.(?:[0-9]+|[xX*])){0,2})\z");
                if (!match.Success || !Parse(match.Groups[2].Value, out var required, out var count))
                    return null;
                var prefix = actual.Major == required.Major &&
                    (count < 2 || actual.Minor == required.Minor) && (count < 3 || actual.Build == required.Build);
                matches &= match.Groups[1].Value switch
                {
                    ">=" => actual >= required,
                    ">" => actual > required && (count == 3 || !prefix),
                    "<" => actual < required,
                    "<=" => actual <= required || prefix,
                    "^" => actual >= required && actual.Major == required.Major &&
                        (required.Major != 0 || count == 1 || actual.Minor == required.Minor &&
                            (required.Minor != 0 || count == 2 || actual.Build == required.Build)),
                    "~" => actual >= required && actual.Major == required.Major && (count == 1 || actual.Minor == required.Minor),
                    _ => prefix,
                };
            }
            result |= matches;
        }
        return result;
    }

    private static bool Parse(string version, out Version result, out int count)
    {
        var values = version.TrimStart('v').Split('.');
        count = Array.FindIndex(values, v => v is "*" or "x" or "X");
        if (count < 0) count = values.Length;
        result = new Version();
        if (count is < 1 or > 4 || values.Skip(count).Any(v => v is not ("*" or "x" or "X"))) return false;
        var numbers = new int[4];
        for (var index = 0; index < count; index++)
            if (!int.TryParse(values[index], out numbers[index]) || numbers[index] < 0) return false;
        result = new Version(numbers[0], numbers[1], numbers[2]);
        return true;
    }
}
