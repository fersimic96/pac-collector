using FluentAssertions;
using PacCollector.Domain.Config;

namespace PacCollector.Domain.Tests.Config;

public class FolderSafetyTests
{
    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\windows")]
    [InlineData(@"C:\Windows\")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:/Windows/System32")]
    [InlineData(@"  C:\Windows  ")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)\Algo")]
    [InlineData(@"D:\datos\..\..\Windows")]
    [InlineData(@"C:relativa")]
    [InlineData("/")]
    [InlineData("/etc")]
    [InlineData("/etc/cron.d")]
    [InlineData("/proc/1")]
    [InlineData("/Users")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Unsafe(string? path) => FolderSafety.IsUnsafe(path).Should().BeTrue();

    [Theory]
    [InlineData(@"D:\lims\entrada")]
    [InlineData(@"C:\ProgramData\PacCollector\db")]
    [InlineData(@"C:\WindowsDatos")]
    [InlineData(@"C:\Program Files Propios\x")]
    [InlineData(@"\\servidor\compartida\lims")]
    [InlineData("/data/hotfolder")]
    [InlineData("/Users/ana/datos")]
    [InlineData("/home/lab/salida")]
    [InlineData("/var/lib/paccollector")]
    public void Safe(string path) => FolderSafety.IsUnsafe(path).Should().BeFalse();
}
