using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Services;

namespace ZTMZ.PacenoteTool.Tests;

public class UpdateServiceTests
{
    [Theory]
    [InlineData("", false, "")]
    [InlineData("1.0", false, "1.0")]
    [InlineData("2.0", false, "")]
    [InlineData("1.0", true, "2.0")]
    public void SkipUsesFinalChoiceAndOnlyClearsOfferedVersion(string previous, bool skip, string expected) =>
        Assert.Equal(expected, UpdateService.ResolveSkippedVersion(previous, "2.0", skip));

    [Fact]
    public void ChecksInstallerFormatWithoutLaunchingIt()
    {
        UpdateService.ValidateInstaller(Environment.ProcessPath!);
        // WPF and test entry assemblies have executable PE headers even with a .dll extension.
        Assert.Throws<InvalidDataException>(() =>
            UpdateService.ValidateInstaller(typeof(ApplicationUpdateDefinition).Assembly.Location));
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "<html>Download unavailable</html>");
            Assert.Throws<BadImageFormatException>(() => UpdateService.ValidateInstaller(file));
            using var executable = File.OpenRead(Environment.ProcessPath!);
            using var image = new System.Reflection.PortableExecutable.PEReader(executable);
            var headers = image.PEHeaders.PEHeader!;
            File.WriteAllBytes(file, image.GetEntireImage().GetContent(0, headers.SizeOfHeaders).ToArray());
            Assert.Throws<InvalidDataException>(() => UpdateService.ValidateInstaller(file));
        }
        finally { File.Delete(file); }
    }
}
