using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace YtmWindows.Core.Tests;

/// <summary>A missing text or name only shows in one language or with a screen reader, so nobody would notice it.</summary>
public class StringFilesTests
{
    private const string ToolTip = ".ToolTipService.ToolTip", Name = ".AutomationProperties.Name";

    private static string[] Keys(string language, [CallerFilePath] string here = "") =>
        [.. XDocument.Load(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "YtmWindows.App", "Strings", language, "Resources.resw"))
            .Root!.Elements("data").Select(e => e.Attribute("name")!.Value).Order()];

    [Fact]
    public void Both_languages_have_the_same_texts() => Assert.Equal(Keys("en-US"), Keys("de-DE"));

    /// <summary>Buttons with a tooltip mostly show only an icon; a screen reader has nothing to read without a name.</summary>
    [Fact]
    public void Everything_with_a_tooltip_has_a_name()
    {
        var keys = Keys("en-US");
        // Its name follows the state of the button (TrackListPage.xaml)
        Assert.Equal(["ToggleLibrary"], keys.Where(k => k.EndsWith(ToolTip)).Select(k => k[..^ToolTip.Length]).Where(k => !keys.Contains(k + Name)));
    }
}
