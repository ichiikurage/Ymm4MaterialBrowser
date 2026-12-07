namespace Ymm4MaterialBrowser;

public sealed record CreditEntry(string Title, string? ParentId, string? Author, string Category, string? LicenseNotation = null);

public enum CreditLayout
{
    /// <summary>■分類 headings, "・素材名 作者名 ID" lines.</summary>
    ByCategory,

    /// <summary>Author headings, material lines underneath.</summary>
    ByAuthor,

    /// <summary>【分類】 headings, author names only (no material
    /// titles), deduplicated within each category.</summary>
    ByCategoryAuthorsOnly,
}

/// <summary>Builds description-box credit text from material entries.
/// Entries sharing a parent ID are listed once. The layout is an original
/// design for this plugin, using only the long-standing conventions of
/// niconico description boxes.</summary>
public static class CreditText
{
    public static string Build(IEnumerable<CreditEntry> entries, CreditLayout layout, bool includeIds)
    {
        var deduped = Dedupe(entries);
        return layout switch
        {
            CreditLayout.ByAuthor => BuildByAuthor(deduped, includeIds),
            CreditLayout.ByCategoryAuthorsOnly => BuildByCategoryAuthorsOnly(deduped),
            _ => BuildByCategory(deduped, includeIds),
        };
    }

    private static List<CreditEntry> Dedupe(IEnumerable<CreditEntry> entries)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<CreditEntry>();
        foreach (var entry in entries)
        {
            var key = entry.ParentId ?? $"{entry.Title}|{entry.Author}";
            if (seen.Add(key))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    private static string BuildByCategory(List<CreditEntry> entries, bool includeIds)
    {
        var groups = GroupBy(entries, e => e.Category);
        return string.Join(
            Environment.NewLine,
            groups.Select(g =>
                $"■{g.Key}{Environment.NewLine}"
                + string.Join(Environment.NewLine, g.Items.Select(e => CategoryLine(e, includeIds)))));
    }

    private static string CategoryLine(CreditEntry entry, bool includeIds)
    {
        var line = $"・{entry.Title}";
        if (!string.IsNullOrWhiteSpace(entry.Author))
        {
            line += $" {entry.Author}";
        }

        if (includeIds && !string.IsNullOrWhiteSpace(entry.ParentId))
        {
            line += $" {entry.ParentId}";
        }

        return line;
    }

    private static string BuildByCategoryAuthorsOnly(List<CreditEntry> entries)
    {
        var groups = GroupBy(entries, e => e.Category);
        return string.Join(
            Environment.NewLine,
            groups.Select(g =>
                $"【{g.Key}】{Environment.NewLine}"
                + string.Join(
                    Environment.NewLine,
                    g.Items
                        .Select(e => string.IsNullOrWhiteSpace(e.Author) ? "作者不明" : e.Author)
                        .Distinct(StringComparer.Ordinal)
                        .Select(author => $"（{author}）"))));
    }

    private static string BuildByAuthor(List<CreditEntry> entries, bool includeIds)
    {
        var groups = GroupBy(entries, e => string.IsNullOrWhiteSpace(e.Author) ? "作者不明" : e.Author);
        return string.Join(
            Environment.NewLine,
            groups.Select(g =>
                $"{g.Key}{Environment.NewLine}"
                + string.Join(Environment.NewLine, g.Items.Select(e => AuthorLine(e, includeIds)))));
    }

    private static string AuthorLine(CreditEntry entry, bool includeIds)
    {
        var line = entry.Title;
        if (includeIds && !string.IsNullOrWhiteSpace(entry.ParentId))
        {
            line += $" {entry.ParentId}";
        }

        return line;
    }

    private static List<(string Key, List<CreditEntry> Items)> GroupBy(
        IEnumerable<CreditEntry> entries, Func<CreditEntry, string> keyOf)
    {
        var order = new List<string>();
        var map = new Dictionary<string, List<CreditEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = keyOf(entry);
            if (!map.TryGetValue(key, out var items))
            {
                items = [];
                map[key] = items;
                order.Add(key);
            }

            items.Add(entry);
        }

        return order.Select(key => (key, map[key])).ToList();
    }
}
