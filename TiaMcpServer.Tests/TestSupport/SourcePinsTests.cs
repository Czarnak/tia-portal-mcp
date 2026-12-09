using Xunit;

namespace TiaMcpServer.Tests.TestSupport;

public sealed class SourcePinsTests
{
    private const string OneLine = """
        private static int Block(int a, int b) { return Call(a, b); }

        private static int Expression(int a) => Call(new[] { a, 1 });

        private static int Next() => 0;
        """;

    private const string Wrapped = """
        private static int Block(
            int a,
            int b
        )
        {
            return Call(
                a,
                b
            );
        }

        private static int Expression(int a) =>
            Call(
                new[]
                {
                    a,
                    1,
                }
            );

        private static int Next() => 0;
        """;

    [Theory]
    [InlineData(OneLine)]
    [InlineData(Wrapped)]
    public void Pins_IgnoreLineWrappingIndentationAndTrailingCommas(string source)
    {
        SourcePins.Contains("return Call(a, b);", source);
        SourcePins.Contains("Call(new[] { a, 1 })", source);
        SourcePins.DoesNotContain("Call(b, a)", source);
        SourcePins.Ordered(source, "Block(", "Expression(", "Next(");
        Assert.Equal(2, SourcePins.Count(source, "Call("));
    }

    [Theory]
    [InlineData(OneLine)]
    [InlineData(Wrapped)]
    public void Member_ReturnsBlockBodyThroughMatchingBrace(string source) =>
        Assert.Equal(
            "privatestaticintBlock(inta,intb){returnCall(a,b);}",
            SourcePins.Member(source, "private static int Block(")
        );

    [Theory]
    [InlineData(OneLine)]
    [InlineData(Wrapped)]
    public void Member_ReturnsExpressionBodyThroughSemicolon(string source) =>
        Assert.Equal(
            "privatestaticintExpression(inta)=>Call(new[]{a,1});",
            SourcePins.Member(source, "private static int Expression(")
        );

    [Fact]
    public void Between_EndsAtTheNextEndMarker() =>
        Assert.Equal(
            "privatestaticintExpression(inta)=>Call(new[]{a,1});",
            SourcePins.Between(
                OneLine,
                "private static int Expression(",
                "private static int Next("
            )
        );

    [Fact]
    public void Ordered_FailsWhenFragmentsAreOutOfOrder() =>
        Assert.ThrowsAny<Exception>(() => SourcePins.Ordered(OneLine, "Next(", "Block("));
}
