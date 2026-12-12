using AIUpdater.Models;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AIUpdater.Services.Parsers;

public sealed class AtomChangelogParser : IChangelogFormatParser
{
    public bool CanParse(string format) =>
        string.Equals(format, "atom", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ChangelogRelease> Parse(string raw) =>
        ParseAtom(raw);

    public static List<ChangelogRelease> ParseAtom(string xml, string? tagPattern = null)
    {
        var releases = new List<ChangelogRelease>();
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException("Не удалось прочитать ленту выпусков Atom.", exception);
        }
        XNamespace ns = "http://www.w3.org/2005/Atom";
        static string ReadTag(string? id) => id is not null && id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..] : "";
        var entries = doc.Descendants(ns + "entry")
            .Select(entry => (Entry: entry, Tag: ReadTag(entry.Element(ns + "id")?.Value)))
            .Where(item => tagPattern is null || Regex.IsMatch(item.Tag, tagPattern, RegexOptions.CultureInvariant))
            .Take(40).ToList();
        var hasRustPrefix = tagPattern is null && entries.Any(item => item.Tag.StartsWith("rust-v", StringComparison.OrdinalIgnoreCase));

        var stableCount = 0;
        var prereleaseCount = 0;
        foreach (var (entry, tag) in entries)
        {
            var title = entry.Element(ns + "title")?.Value?.Trim() ?? "";
            var updated = ChangelogParseHelper.FormatIsoDate(entry.Element(ns + "updated")?.Value);
            var tagFromId = tag.Length > 0 ? tag : title;
            if (hasRustPrefix && !tagFromId.StartsWith("rust-v", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var version = ChangelogFormatter.NormalizeVersion(tagFromId) ?? ChangelogFormatter.NormalizeVersion(title) ?? title;
            var isPrerelease = ChangelogFormatter.IsPrereleaseVersion(tagFromId) || ChangelogFormatter.IsPrereleaseVersion(version);
            if (isPrerelease)
            {
                if (prereleaseCount >= 12)
                {
                    continue;
                }

                prereleaseCount++;
            }
            else
            {
                if (stableCount >= 12)
                {
                    continue;
                }

                stableCount++;
            }

            var htmlBody = entry.Element(ns + "content")?.Value ?? "";
            var plainBody = ChangelogParseHelper.HtmlToMarkdownLines(htmlBody);
            var groups = ChangelogParseHelper.ParseBodyIntoGroups(plainBody, title);

            releases.Add(new()
            {
                Version = version,
                Title = string.IsNullOrWhiteSpace(title) ? $"v{version}" : title,
                PublishedAt = updated,
                IsPrerelease = isPrerelease,
                Groups = groups,
            });
        }

        return releases;
    }
}
