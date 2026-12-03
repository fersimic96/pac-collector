using FluentAssertions;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Filesystem;

namespace PacCollector.Infrastructure.Tests.Filesystem;

// mirar una carpeta en el disco sin tocarla
public class FolderProbeTests
{
    [Fact]
    public void TellsAnExistingFolder_FromAMissingOne_FromAFile()
    {
        using var td = new TempDir();
        var folder = Directory.CreateDirectory(td.File("LB_706")).FullName;
        var file = td.File("informe.txt");
        File.WriteAllText(file, "x");
        var probe = new FolderProbe();

        probe.Look(folder).Should().Be(FolderOnDisk.Exists);
        probe.Look(td.File("LB_70")).Should().Be(FolderOnDisk.Missing, "una carpeta mal escrita no existe");
        probe.Look(Path.Combine(folder, "adentro", "mas-adentro")).Should().Be(FolderOnDisk.Missing);
        probe.Look(file).Should().Be(FolderOnDisk.IsAFile);
    }

    [Fact]
    public void Looking_DoesNotCreateAnything()
    {
        using var td = new TempDir();
        var missing = td.File("no-existe");

        new FolderProbe().Look(missing);

        Directory.Exists(missing).Should().BeFalse("solo se mira: no se crea la carpeta ni se escribe nada");
        Directory.GetFileSystemEntries(td.Path).Should().BeEmpty();
    }
}
