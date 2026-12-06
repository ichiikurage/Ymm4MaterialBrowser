namespace Ymm4MaterialBrowser;

public sealed record DecodedLicense(
    string UsageRange,
    string ParentChildRegistration,
    string RightsNotation,
    string Monetization,
    string CommercialUse);

/// <summary>Decodes Commons-style license notations such as "I-O-O-OR-OR"
/// (range / parent-child registration / rights notation / monetization
/// (individual, corporate) / commercial use (individual, corporate)) and
/// aggregates the strictest conditions across materials, using the same
/// severity orders as CommonsLicenseViewer.</summary>
public static class LicenseCode
{
    public static DecodedLicense? Decode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var parts = code.Split('-');
        if (parts.Length != 5)
        {
            return null;
        }

        var range = DecodeRange(parts[0]);
        var oyako = DecodeRequired(parts[1]);
        var kenri = DecodeRequired(parts[2]);
        var monetization = DecodePair(parts[3]);
        var commercial = DecodePair(parts[4]);

        if (range is null || oyako is null || kenri is null || monetization is null || commercial is null)
        {
            return null;
        }

        return new DecodedLicense(range, oyako, kenri, monetization, commercial);
    }

    /// <summary>Splits a notation into its raw code parts for editing, or
    /// null when the notation does not follow the expected format.</summary>
    public static (string Range, string Oyako, string Kenri, char MonetInd, char MonetCorp, char CommInd, char CommCorp)? Split(string? code)
    {
        if (Decode(code) is null)
        {
            return null;
        }

        var parts = code!.Split('-');
        return (parts[0], parts[1], parts[2], parts[3][0], parts[3][1], parts[4][0], parts[4][1]);
    }

    /// <summary>Builds a notation from its raw code parts.</summary>
    public static string Compose(string range, string oyako, string kenri, char monetInd, char monetCorp, char commInd, char commCorp)
        => $"{range}-{oyako}-{kenri}-{monetInd}{monetCorp}-{commInd}{commCorp}";

    /// <summary>One-line summary of the strictest conditions across the
    /// given notations, or null when none of them decode.</summary>
    public static string? StrictestSummary(IEnumerable<string?> codes)
    {
        var valid = codes
            .Where(c => !string.IsNullOrWhiteSpace(c) && Decode(c) is not null)
            .Select(c => c!.Split('-'))
            .ToList();

        if (valid.Count == 0)
        {
            return null;
        }

        var worstRange = valid.Select(p => p[0]).MaxBy(RangeSeverity)!;
        var worstMonetI = valid.Select(p => p[3][0]).MaxBy(AllowanceSeverity);
        var worstMonetC = valid.Select(p => p[3][1]).MaxBy(AllowanceSeverity);
        var worstCommI = valid.Select(p => p[4][0]).MaxBy(AllowanceSeverity);
        var worstCommC = valid.Select(p => p[4][1]).MaxBy(AllowanceSeverity);

        return $"利用範囲: {DecodeRange(worstRange)}"
               + $" / 収益化: {DecodeAllowance(worstMonetI)}/{DecodeAllowance(worstMonetC)}"
               + $" / 営利利用: {DecodeAllowance(worstCommI)}/{DecodeAllowance(worstCommC)}";
    }

    private static int RangeSeverity(string code) => code switch
    {
        "A" => 0, // anywhere
        "I" => 1, // internet in general
        "N" => 2, // niconico services only (strictest)
        _ => -1,
    };

    private static int AllowanceSeverity(char code) => code switch
    {
        'O' => 0, // OK
        'R' => 1, // contact required
        'N' => 2, // not allowed (strictest)
        _ => -1,
    };

    private static string? DecodeRange(string code) => code switch
    {
        "A" => "どこでも",
        "I" => "インターネット全般",
        "N" => "ニコニコ関連サービスのみ",
        _ => null,
    };

    private static string? DecodeRequired(string code) => code switch
    {
        "O" => "任意",
        "R" => "必須",
        _ => null,
    };

    private static string? DecodeAllowance(char code) => code switch
    {
        'O' => "OK",
        'R' => "要連絡",
        'N' => "NG",
        _ => null,
    };

    private static string? DecodePair(string code)
    {
        if (code.Length != 2)
        {
            return null;
        }

        var individual = DecodeAllowance(code[0]);
        var corporate = DecodeAllowance(code[1]);
        return individual is null || corporate is null ? null : $"{individual}/{corporate}";
    }
}
