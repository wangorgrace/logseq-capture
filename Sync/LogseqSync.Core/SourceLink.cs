using System.Text.RegularExpressions;

namespace LogseqSync.Core;

public static class SourceLink
{
    private static readonly Regex LinkPattern = new(
        @"logseq://graph/[^\s)]*?block-id=([0-9a-fA-F-]{36})",
        RegexOptions.Compiled);

    private static readonly Regex LoosePattern = new(
        @"^([0-9a-fA-F-]{36})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryGetBlockUuid(string? note, out string blockUuid)
    {
        blockUuid = "";
        if (string.IsNullOrEmpty(note))
            return false;

        var match = LinkPattern.Match(note);
        if (match.Success)
            return Accept(match.Groups[1].Value, out blockUuid);

        var index = note.IndexOf("block-id=", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return false;
        var rest = Uri.UnescapeDataString(note[(index + "block-id=".Length)..]);
        match = LoosePattern.Match(rest);
        return match.Success && Accept(match.Groups[1].Value, out blockUuid);
    }

    private static bool Accept(string candidate, out string blockUuid)
    {
        blockUuid = "";
        if (!Guid.TryParse(candidate, out var guid) || guid == Guid.Empty)
            return false;
        blockUuid = candidate;
        return true;
    }
}
