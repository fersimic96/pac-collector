using FluentAssertions;
using PacCollector.Infrastructure.Hotfolder;

namespace PacCollector.Infrastructure.Tests.Hotfolder;

// con que bytes escribe una plantilla su archivo
public class TemplateEncodingTests
{
    [Fact]
    public void Utf8_EscribeLaEñeEnDosBytes_SinMarca()
    {
        TemplateEncoding.GetBytes("utf-8", "ñ").Should().Equal(0xC3, 0xB1);
    }

    [Fact]
    public void Utf8ConMarca_EmpiezaConLosTresBytesDeLaMarca()
    {
        TemplateEncoding.GetBytes("utf-8-bom", "A").Should().Equal(0xEF, 0xBB, 0xBF, 0x41);
    }

    [Fact]
    public void Windows1252_EscribeLaEñeYElGradoEnUnByte()
    {
        TemplateEncoding.GetBytes("windows-1252", "ñ°").Should().Equal(0xF1, 0xB0);
    }

    [Fact]
    public void Windows1252_UnaLetraQueNoTieneNoImpideEscribirElArchivo()
    {
        // un caracter chino no existe en windows-1252: queda "?"
        TemplateEncoding.GetBytes("windows-1252", "a中").Should().Equal(0x61, 0x3F);
        // la beta griega tampoco existe, pero Windows la cambia por la letra mas parecida (ß)
        TemplateEncoding.GetBytes("windows-1252", "β").Should().Equal(0xDF);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("UTF-8")]
    [InlineData("utf8")]
    [InlineData("utf-8-bom")]
    [InlineData("windows-1252")]
    [InlineData("Windows-1252")]
    [InlineData("cp1252")]
    public void NombresConocidos(string name) => TemplateEncoding.IsKnown(name).Should().BeTrue();

    [Theory]
    [InlineData("ebcdic")]
    [InlineData("latin9")]
    public void NombresDesconocidos(string name) => TemplateEncoding.IsKnown(name).Should().BeFalse();

    [Fact]
    public void SinNombre_EsUtf8()
    {
        TemplateEncoding.IsKnown(null).Should().BeTrue();
        TemplateEncoding.GetBytes(null, "ñ").Should().Equal(0xC3, 0xB1);
    }
}
