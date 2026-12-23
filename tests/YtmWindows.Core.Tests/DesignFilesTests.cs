using System.Runtime.CompilerServices;
using System.Xml.Linq;
using YtmWindows.Core.Settings;

namespace YtmWindows.Core.Tests;

/// <summary>A key missing in one design would only show as a crash once somebody chooses that design.</summary>
public class DesignFilesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Folder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "YtmWindows.App", "Styles", "Designs"));

    private static string[] Keys(AppDesign design) =>
        [.. XDocument.Load(Path.Combine(Folder(), design + ".xaml")).Root!.Elements()
            .Select(e => $"{e.Attribute(X + "Key")!.Value} ({(e.Name.LocalName.EndsWith("Brush") ? "Brush" : e.Name.LocalName)})").Order()];

    [Fact]
    public void Every_design_has_a_file_and_every_file_a_design() =>
        Assert.Equal(Enum.GetNames<AppDesign>().Order(),
            Directory.GetFiles(Folder(), "*.xaml").Select(f => Path.GetFileNameWithoutExtension(f)).Order());

    [Theory]
    [MemberData(nameof(Others))]
    public void Every_design_sets_the_same_values(AppDesign design) =>
        Assert.Equal(Keys(AppDesign.YouTube), Keys(design));

    public static TheoryData<AppDesign> Others => [.. Enum.GetValues<AppDesign>().Where(d => d != AppDesign.YouTube)];
}
