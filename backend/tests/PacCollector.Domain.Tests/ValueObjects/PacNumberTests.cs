using System.Text;
using FluentAssertions;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Tests.ValueObjects;

public class PacNumberTests
{
    [Theory]
    [InlineData("142.7", 142.7)]
    [InlineData(" 142.7 ", 142.7)]
    [InlineData("142,7", 142.7)]
    [InlineData("210,5", 210.5)]
    [InlineData("-5,7", -5.7)]
    [InlineData("-5.7", -5.7)]
    [InlineData("31", 31)]
    [InlineData("+0.5", 0.5)]
    public void ReadsNumbersWithDotOrComma(string text, double expected)
    {
        PacNumber.TryParse(text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Theory]
    [InlineData("---")]
    [InlineData("N/D")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("1,234.5")]
    [InlineData("1.234,5")]
    [InlineData("12 C")]
    [InlineData("NaN")]
    [InlineData("1e5")]
    public void RejectsWhatIsNotAPlainNumber(string? text)
        => PacNumber.TryParse(text, out _).Should().BeFalse();
}

public class DistillationCurveSkippingTests
{
    [Fact]
    public void AnOutOfRangePoint_IsDropped_AndTheRestOfTheCurveIsKept()
    {
        var points = new[]
        {
            new CurvePoint(10, 180.1),
            new CurvePoint(150, 999),      // fuera de rango
            new CurvePoint(50, 232.5),
            new CurvePoint(-1, 100),       // fuera de rango
        };

        var curve = DistillationCurve.CreateSkippingInvalid(points, out var skipped);

        skipped.Should().Be(2);
        curve.Points.Select(p => p.PctRecovered).Should().Equal(10, 50);
    }

    [Fact]
    public void AllValid_NothingIsDropped()
    {
        var curve = DistillationCurve.CreateSkippingInvalid(new[] { new CurvePoint(0, 30), new CurvePoint(100, 300) }, out var skipped);

        skipped.Should().Be(0);
        curve.Count.Should().Be(2);
    }
}

public class MessageTextTests
{
    [Fact]
    public void ValidUtf8_IsReadAsUtf8()
        => MessageText.Decode(Encoding.UTF8.GetBytes("MUÑOZ 25 °C")).Should().Be("MUÑOZ 25 °C");

    [Fact]
    public void TextInWindowsEncoding_IsNotDamaged()
    {
        // así mandan los equipos el símbolo de grado y las letras con tilde: un byte cada una
        var bytes = Encoding.Latin1.GetBytes("MUÑOZ 25 °C");

        MessageText.Decode(bytes).Should().Be("MUÑOZ 25 °C", "antes quedaba con caracteres de reemplazo");
    }

    [Fact]
    public void Utf8ByteOrderMark_IsRemoved()
        => MessageText.Decode(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}' }).Should().Be("{}");
}
