using FluentAssertions;
using PacCollector.Domain.Config;

namespace PacCollector.Domain.Tests.Config;

// La carpeta que escribe el usuario tiene que estar escrita para el sistema donde
// corre el programa. El caso de todos los dias: el programa corre en Docker (Linux)
// y la carpeta se escribe como se la ve en Windows.
public class FolderPathRuleTests
{
    private const bool OnWindows = true;
    private const bool OnLinuxOrDocker = false;

    [Theory]
    [InlineData("/export/LB_706")]
    [InlineData("/export")]
    [InlineData("/mnt/lims/entrada")]
    [InlineData("  /export/LB_706  ")]
    public void OnLinuxOrDocker_AFolderThatStartsWithSlash_IsFine(string path)
        => FolderPathRule.Check(path, OnLinuxOrDocker).Should().Be(FolderPathProblem.None);

    [Theory]
    [InlineData(@"C:\lims\entrada")]
    [InlineData(@"c:\Users\rocio\Desktop\salida")]
    [InlineData("D:/lims/entrada")]
    [InlineData(@"\\nuc\lims\LB_701_DEST_OPTIDIST")]
    public void OnLinuxOrDocker_AWindowsFolder_IsAProblem(string path)
        => FolderPathRule.Check(path, OnLinuxOrDocker).Should().Be(FolderPathProblem.WindowsPathOnUnix);

    [Theory]
    [InlineData(@"C:\lims\entrada")]
    [InlineData("D:/lims/entrada")]
    [InlineData(@"\\nuc\lims\LB_701_DEST_OPTIDIST")]
    public void OnWindows_AWindowsFolder_IsFine(string path)
        => FolderPathRule.Check(path, OnWindows).Should().Be(FolderPathProblem.None);

    [Theory]
    [InlineData("/export/LB_706")]
    [InlineData("/mnt/lims")]
    public void OnWindows_AFolderThatStartsWithSlash_IsAProblem(string path)
        => FolderPathRule.Check(path, OnWindows).Should().Be(FolderPathProblem.UnixPathOnWindows);

    [Theory]
    [InlineData("LB_706")]
    [InlineData("export/LB_706")]
    [InlineData(@"export\LB_706")]
    [InlineData("./salida")]
    [InlineData("C:")]
    [InlineData("C:salida")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void AFolderThatIsNotAFullPath_IsAProblem_Everywhere(string? path)
    {
        FolderPathRule.Check(path, OnLinuxOrDocker).Should().Be(FolderPathProblem.NotAFullPath);
        FolderPathRule.Check(path, OnWindows).Should().Be(FolderPathProblem.NotAFullPath);
    }
}
