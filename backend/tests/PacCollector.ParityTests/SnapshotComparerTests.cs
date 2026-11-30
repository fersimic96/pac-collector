using FluentAssertions;

namespace PacCollector.ParityTests;

// 6.3 del analisis: un test de paridad sin su archivo de referencia tiene que fallar.
// Antes lo creaba y daba OK, asi que borrar una referencia no rompia nada.
public class SnapshotComparerTests
{
    [Fact]
    public void AMissingReference_FailsTheTest_InsteadOfCreatingIt()
    {
        if (SnapshotComparer.UpdateRequested) return;   // se pidio rehacer las referencias a proposito
        var name = "referencia-que-no-existe-" + Guid.NewGuid().ToString("N");
        var path = Path.Combine(AppContext.BaseDirectory, "Snapshots", name + ".json");

        var text = () => SnapshotComparer.AssertMatchesTextSnapshot("cualquier cosa", name);
        var json = () => SnapshotComparer.AssertMatchesSnapshot(new { a = 1 }, name);

        text.Should().Throw<FileNotFoundException>().WithMessage("*falta la referencia*");
        json.Should().Throw<FileNotFoundException>();
        File.Exists(path).Should().BeFalse("no se crea nada a escondidas");
    }

    [Fact]
    public void AReferenceThatDiffers_FailsTheTest()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Snapshots");
        Directory.CreateDirectory(dir);
        var name = "referencia-de-prueba-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(dir, name + ".json"), "lo que acepta el LIMS");
        try
        {
            var same = () => SnapshotComparer.AssertMatchesTextSnapshot("lo que acepta el LIMS", name);
            var different = () => SnapshotComparer.AssertMatchesTextSnapshot("otra cosa", name);

            same.Should().NotThrow();
            different.Should().Throw<Exception>();
        }
        finally
        {
            File.Delete(Path.Combine(dir, name + ".json"));
        }
    }
}
