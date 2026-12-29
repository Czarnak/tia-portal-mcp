using System.Text;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

/// <summary>
/// The one sanitizer for compiler text in every compile report (<c>compile_check</c> and import
/// outcomes): removes worker staging names (<c>tia-mcp-</c> prefix), drive-letter and UNC paths,
/// and replaces control characters with spaces. Project-relative labels are kept. Linear; returns
/// the input instance when nothing changes.
/// </summary>
internal static class CompileDiagnosticSanitizer
{
    internal const string Marker = "[removed]";
    private const string StagingPrefix = "tia-mcp-";

    public static string Sanitize(string text, out bool removed)
    {
        removed = false;
        if (string.IsNullOrEmpty(text))
            return text;

        StringBuilder? builder = null;
        var copiedTo = 0;
        var index = 0;
        while (index < text.Length)
        {
            var end = MatchEnd(text, index);
            if (end > index)
            {
                builder ??= new StringBuilder(text.Length);
                builder.Append(text, copiedTo, index - copiedTo).Append(Marker);
                removed = true;
                index = copiedTo = end;
                continue;
            }

            if (char.IsControl(text[index]))
            {
                builder ??= new StringBuilder(text.Length);
                builder.Append(text, copiedTo, index - copiedTo).Append(' ');
                copiedTo = index + 1;
            }
            index++;
        }

        if (builder is null)
            return text;
        return builder.Append(text, copiedTo, text.Length - copiedTo).ToString();
    }

    // Returns the exclusive end of a removable token starting at index, or index for none.
    private static int MatchEnd(string text, int index)
    {
        if (IsStagingStart(text, index))
            return TrimTrailingPunctuation(
                text,
                index,
                ScanWhile(text, index + StagingPrefix.Length, IsNameChar)
            );

        if (IsDrivePathStart(text, index) || IsUncPathStart(text, index))
        {
            var quote =
                index > 0 && (text[index - 1] == '"' || text[index - 1] == '\'')
                    ? text[index - 1]
                    : '\0';
            if (quote != '\0')
            {
                var close = text.IndexOf(quote, index);
                return close < 0 ? text.Length : close;
            }
            return TrimTrailingPunctuation(text, index, UnquotedPathEnd(text, index));
        }

        return index;
    }

    private static bool IsStagingStart(string text, int index) =>
        (index == 0 || !IsNameChar(text[index - 1]))
        && string.Compare(
            text,
            index,
            StagingPrefix,
            0,
            StagingPrefix.Length,
            StringComparison.OrdinalIgnoreCase
        ) == 0
        && text.Length - index >= StagingPrefix.Length;

    private static bool IsDrivePathStart(string text, int index) =>
        index + 2 < text.Length
        && IsAsciiLetter(text[index])
        && text[index + 1] == ':'
        && (text[index + 2] == '\\' || text[index + 2] == '/')
        && (index == 0 || !char.IsLetterOrDigit(text[index - 1]));

    private static bool IsUncPathStart(string text, int index) =>
        index + 2 < text.Length
        && text[index] == '\\'
        && text[index + 1] == '\\'
        && text[index + 2] != '\\'
        && !char.IsWhiteSpace(text[index + 2])
        && (index == 0 || text[index - 1] != '\\');

    private static int ScanWhile(string text, int index, Func<char, bool> predicate)
    {
        while (index < text.Length && predicate(text[index]))
            index++;
        return index;
    }

    // A sentence-ending period or list separator after a token belongs to the sentence.
    private static int TrimTrailingPunctuation(string text, int start, int end)
    {
        while (
            end > start + 1
            && (text[end - 1] == '.' || text[end - 1] == ',' || text[end - 1] == ';')
        )
            end--;
        return end;
    }

    private static bool IsNameChar(char c) =>
        char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.';

    // Spaces can occur anywhere in a path. Keep prose after a filename extension, but
    // scan to the next delimiter or absolute path in case a later separator or filename
    // shows that the path continues. With no clear filename, redact the entire span.
    private static int UnquotedPathEnd(string text, int start)
    {
        var end = start + 2; // Skip the drive prefix or the two leading backslashes.
        var fileEnd = -1;
        var hasExtension = false;
        while (end < text.Length)
        {
            var c = text[end];
            if (
                char.IsControl(c)
                || c is ':' or '"' or '<' or '>' or '|'
                || IsDrivePathStart(text, end)
                || IsUncPathStart(text, end)
            )
                break;

            if (c is '/' or '\\')
            {
                fileEnd = -1;
                hasExtension = false;
            }
            // A version such as "Line 1.0" can be part of a longer folder name.
            else if (c == '.' && end + 1 < text.Length && char.IsLetter(text[end + 1]))
                hasExtension = true;
            else if (hasExtension && char.IsWhiteSpace(c))
            {
                fileEnd = end;
                hasExtension = false;
            }
            end++;
        }

        if (!hasExtension && fileEnd >= 0)
            return fileEnd;
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        return end;
    }

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
}
