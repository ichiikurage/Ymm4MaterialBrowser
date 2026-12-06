using System.Text.RegularExpressions;

namespace Ymm4MaterialBrowser;

/// <summary>Parses parent-work IDs and license notation out of file names,
/// following the same rules as the material-folder auto-registration tool:
/// an ID anywhere in the name is enough; the bracket notation is optional.</summary>
public static partial class FilenameParser
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
        // PSD is scanned and treated as an image for search, usage
        // detection and drag & drop, but WPF cannot decode it, so it
        // shows no thumbnail or preview.
        ".psd",
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".ogg", ".flac",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".mov", ".mkv", ".webm",
    };

    public static bool IsTargetExtension(string extension)
        => ImageExtensions.Contains(extension)
           || AudioExtensions.Contains(extension)
           || VideoExtensions.Contains(extension);

    public static MaterialKind KindOf(string extension)
    {
        if (ImageExtensions.Contains(extension))
        {
            return MaterialKind.Image;
        }

        if (AudioExtensions.Contains(extension))
        {
            return MaterialKind.Audio;
        }

        if (VideoExtensions.Contains(extension))
        {
            return MaterialKind.Video;
        }

        return MaterialKind.Other;
    }

    [GeneratedRegex(@"(sm|nm|so|nc|im|mg|lv|td|gm|ss)\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ParentIdRegex();

    // License notation such as [I-O-O-OR-OR] at the end of the file name.
    [GeneratedRegex(@"\[([A-Z]{1,2}(?:-[A-Z]{1,2})+)\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex LicenseRegex();

    // Commons-style naming: {id}_{work title}@{author}_[{license}] — the
    // middle part is the work title when the name follows this convention,
    // and the @ segment, when present, is the author name.
    [GeneratedRegex(@"^(?:sm|nm|so|nc|im|mg|lv|td|gm|ss)\d+_(?<title>.+?)(?:@(?<author>.+?))?(?:_\[[^\]]+\])?$", RegexOptions.IgnoreCase)]
    private static partial Regex WorkTitleRegex();

    public static MaterialItem Parse(string fullPath)
    {
        var extension = System.IO.Path.GetExtension(fullPath);
        var nameWithoutExtension = System.IO.Path.GetFileNameWithoutExtension(fullPath);

        var idMatch = ParentIdRegex().Match(nameWithoutExtension);
        var licenseMatch = LicenseRegex().Match(nameWithoutExtension);
        var titleMatch = WorkTitleRegex().Match(nameWithoutExtension);

        var item = new MaterialItem(
            fullPath,
            KindOf(extension),
            idMatch.Success ? idMatch.Value.ToLowerInvariant() : null,
            licenseMatch.Success ? licenseMatch.Groups[1].Value.ToUpperInvariant() : null)
        {
            ParsedTitle = titleMatch.Success ? titleMatch.Groups["title"].Value : null,
            ParsedAuthor = titleMatch.Success && titleMatch.Groups["author"].Success
                ? titleMatch.Groups["author"].Value
                : null,
        };
        return item;
    }
}
