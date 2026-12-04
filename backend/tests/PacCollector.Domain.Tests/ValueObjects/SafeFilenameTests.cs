using FluentAssertions;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Tests.ValueObjects;

public class SafeFilenameTests
{
    [Fact]
    public void ReplacesPathSeparators()
    {
        SafeFilename.Sanitize("a/b\\c").AsString.Should().Be("a_b_c");
    }

    [Fact]
    public void CollapsesDoubleSpaceAndReplacesWithUnderscore()
    {
        SafeFilename.Sanitize("foo  bar").AsString.Should().Be("foo_bar");
    }

    [Fact]
    public void HandlesRealOptiPmdPattern()
    {
        var combined = "25 Apr 2026_14:45 ";
        SafeFilename.Sanitize(combined).AsString.Should().Be("25_Apr_2026_14_45");
    }

    [Theory]
    [InlineData("Tk 110-20260512.txt", "Tk 110-20260512.txt")]   // como nombra IRIS el archivo de LIMS
    [InlineData("  NAFTA CV1.txt  ", "NAFTA CV1.txt")]            // los espacios de las puntas no
    [InlineData("a/b c.txt", "a_b c.txt")]
    [InlineData("muestra . ", "muestra")]                         // Windows descarta puntos y espacios del final
    public void KeepSpaces_LeavesInnerSpacesAsTheyAre(string input, string expected)
    {
        SafeFilename.Sanitize(input, keepSpaces: true).AsString.Should().Be(expected);
    }

    [Fact]
    public void KeepSpaces_StillProtectsReservedAndDotNames()
    {
        SafeFilename.Sanitize("NUL.txt", keepSpaces: true).AsString.Should().Be("_NUL.txt");
        SafeFilename.Sanitize("..", keepSpaces: true).AsString.Should().Be("_");
    }

    [Theory]
    [InlineData("TK 110/20", "TK 110_20")]
    [InlineData("a\\b:c", "a_b_c")]
    [InlineData("1009602", "1009602")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ReplaceForbiddenChars_OnlyTouchesWhatCannotGoInAName(string? input, string expected)
    {
        SafeFilename.ReplaceForbiddenChars(input).Should().Be(expected);
    }
}
