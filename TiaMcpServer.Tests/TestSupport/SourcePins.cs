using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace TiaMcpServer.Tests.TestSupport;

// Whitespace-insensitive matching for tests that pin production source text. Both the source and
// the pinned fragment are compacted, so formatter line wrapping and indentation (CSharpier) do not
// change what a pin checks. Every method accepts raw or already compacted text.
internal static partial class SourcePins
{
    private static readonly ConditionalWeakTable<string, string> Compacted = new();

    // Removes all whitespace, then any comma directly before a closing bracket: CSharpier adds
    // trailing commas to multi-line initializers and switch expressions. Idempotent.
    public static string Compact(string text) =>
        Compacted.GetValue(
            text,
            static value => TrailingComma().Replace(Whitespace().Replace(value, ""), "")
        );

    public static string Read(params string[] parts) =>
        Compact(File.ReadAllText(RepositoryFiles.Path(parts)));

    public static void Contains(string expected, string source) =>
        Assert.Contains(Compact(expected), Compact(source), StringComparison.Ordinal);

    public static void DoesNotContain(string expected, string source) =>
        Assert.DoesNotContain(Compact(expected), Compact(source), StringComparison.Ordinal);

    public static int IndexOf(string source, string value, int startIndex = 0) =>
        Compact(source).IndexOf(Compact(value), startIndex, StringComparison.Ordinal);

    public static int Count(string source, string value) =>
        RepositoryFiles.CountOccurrences(Compact(source), Compact(value));

    public static void Ordered(string source, params string[] fragments)
    {
        var position = -1;
        foreach (var fragment in fragments)
        {
            var next = IndexOf(source, fragment, position + 1);
            Assert.True(next > position, $"Missing or out of order: {fragment}");
            position = next;
        }
    }

    // The compacted member that starts with the declaration: through its matching closing brace
    // for a block body, or through the terminating semicolon for an expression body.
    public static string Member(string source, string declaration)
    {
        var text = Compact(source);
        var start = IndexOf(text, declaration);
        Assert.True(start >= 0, $"Missing member: {declaration}");
        var end = MemberEnd(text, start);
        return text.Substring(start, end - start + 1);
    }

    // Text between the first occurrence of start and the next occurrence of end after it.
    public static string Between(string source, string start, string end)
    {
        var text = Compact(source);
        var from = IndexOf(text, start);
        Assert.True(from >= 0, $"Missing start: {start}");
        var to = IndexOf(text, end, from + 1);
        Assert.True(to > from, $"Missing end after start: {end}");
        return text.Substring(from, to - from);
    }

    private static int MemberEnd(string text, int index)
    {
        var depth = 0;
        for (; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case '{' when depth == 0:
                    return BlockEnd(text, index);
                case '=' when depth == 0 && index + 1 < text.Length && text[index + 1] == '>':
                    return ExpressionEnd(text, index + 2);
            }
        }

        throw new InvalidOperationException("Missing member body.");
    }

    private static int BlockEnd(string text, int open)
    {
        var depth = 0;
        for (var index = open; index < text.Length; index++)
        {
            if (text[index] == '{')
                depth++;
            if (text[index] == '}' && --depth == 0)
                return index;
        }

        throw new InvalidOperationException("Missing closing brace.");
    }

    private static int ExpressionEnd(string text, int index)
    {
        var depth = 0;
        for (; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ';' when depth == 0:
                    return index;
            }
        }

        throw new InvalidOperationException("Missing terminating semicolon.");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@",(?=[)\]}])")]
    private static partial Regex TrailingComma();
}
