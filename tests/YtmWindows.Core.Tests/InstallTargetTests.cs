using YtmWindows.Setup;

namespace YtmWindows.Core.Tests;

/// <summary>A mistake here deletes files of the user: Velopack empties the folder it is pointed at.</summary>
public class InstallTargetTests : IDisposable
{
    private const string Id = "ytm-windows";
    private readonly string _dir = Directory.CreateTempSubdirectory("ytm-target-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Folder(string name, params string[] files)
    {
        var folder = Path.Combine(_dir, name);
        Directory.CreateDirectory(folder);
        foreach (var file in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
        return folder;
    }

    private string Installation(string name, string id = Id, string version = "0.5.0")
    {
        var folder = Folder(name, "Update.exe", "current/YtmWindows.exe", "current/sq.version");
        File.WriteAllText(Path.Combine(folder, "current", "sq.version"),
            $"<package><metadata>\n<id>{id}</id>\n<title>YTM</title>\n<version>{version}</version>\n</metadata></package>");
        return folder;
    }

    [Fact]
    public void A_chosen_folder_gets_a_folder_for_the_app()
    {
        var games = Folder("Games", "save.dat");
        var target = InstallTarget.InsideOf(games, Id);
        Assert.Equal(Path.Combine(games, Id), target.Folder);
        Assert.Equal(TargetState.Free, target.State);
        Assert.True(target.CanInstall);
    }

    [Fact]
    public void A_folder_with_other_files_is_refused_even_if_it_has_our_name()
    {
        Folder($"Tools/{Id}", "notes.txt");
        foreach (var chosen in new[] { "Tools", $"Tools/{Id}" })
        {
            var target = InstallTarget.InsideOf(Path.Combine(_dir, chosen), Id);
            Assert.Equal(Path.Combine(_dir, "Tools", Id), target.Folder);
            Assert.Equal(TargetState.Foreign, target.State);
            Assert.False(target.CanInstall);
        }
    }

    [Fact]
    public void A_file_in_the_place_of_the_folder_is_refused()
    {
        Folder("Apps", Id);
        Assert.False(InstallTarget.InsideOf(Path.Combine(_dir, "Apps"), Id).CanInstall);
    }

    [Fact]
    public void An_installation_is_recognised_under_any_name()
    {
        var target = InstallTarget.InsideOf(Installation("Music", version: "0.4.0"), Id);
        Assert.Equal(Path.Combine(_dir, "Music"), target.Folder);
        Assert.Equal(TargetState.Installed, target.State);
        Assert.Equal("0.4.0", target.InstalledVersion);
        Assert.True(target.CanInstall);
    }

    [Fact]
    public void Another_app_made_with_velopack_is_not_ours() =>
        Assert.Equal(TargetState.Foreign, InstallTarget.Inspect(Installation("Other", id: "other-app"), Id).State);

    [Fact]
    public void An_empty_folder_is_free() =>
        Assert.Equal(TargetState.Free, InstallTarget.Inspect(Folder("Empty"), Id).State);

    [Fact]
    public void Remains_in_the_default_folder_do_not_stop_the_installation()
    {
        Folder(Id, "packages/old.nupkg");
        var target = InstallTarget.Default(_dir, Id);
        Assert.Equal(TargetState.Foreign, target.State);
        Assert.True(target.CanInstall);
    }

    [Fact]
    public void No_backslash_at_the_end_reaches_the_command_line()
    {
        Assert.Equal(Path.Combine(_dir, "Apps", Id), InstallTarget.InsideOf(Path.Combine(_dir, "Apps") + @"\", Id).Folder);
        Assert.EndsWith(Id, InstallTarget.InsideOf(Path.GetPathRoot(_dir)!, Id).Folder);
    }
}
