using ONI_Together_DedicatedServer;
using ONI_Together_DedicatedServer.Security;
using Xunit;

public sealed class ServerPathsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "oni-paths-" + Guid.NewGuid().ToString("N"));

    public ServerPathsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Choose(Dictionary<string, string> env, string? appData) =>
        ServerPaths.ChooseDataDirectory(n => env.GetValueOrDefault(n), Path.Combine(_root, "app"), appData, Directory.Exists, File.Exists);

    private string AppData => Path.Combine(_root, "not-created-yet");

    [Fact]
    public void Uses_the_user_folder_even_when_it_does_not_exist_yet()
    {
        Assert.Equal(Path.Combine(AppData, ServerPaths.AppName), Choose(new(), AppData));
    }

    [Fact]
    public void Environment_wins_over_everything()
    {
        Directory.CreateDirectory(Path.Combine(_root, "app", "data", "saves"));
        string wanted = Path.Combine(_root, "wanted");
        Assert.Equal(wanted, Choose(new() { ["ONI_DATA_DIR"] = wanted }, AppData));
    }

    [Fact]
    public void A_data_folder_next_to_the_server_is_used()
    {
        Directory.CreateDirectory(Path.Combine(_root, "app", "data", "saves"));
        Assert.Equal(Path.Combine(_root, "app", "data"), Choose(new(), AppData));
    }

    [Fact]
    public void An_unrelated_data_folder_is_ignored()
    {
        Directory.CreateDirectory(Path.Combine(_root, "app", "data"));
        Assert.Equal(Path.Combine(AppData, ServerPaths.AppName), Choose(new(), AppData));
    }

    [Fact]
    public void Systemd_state_directory_is_used_on_unix()
    {
        if (OperatingSystem.IsWindows())
            return;
        Assert.Equal("/var/lib/oni", Choose(new() { ["STATE_DIRECTORY"] = "/var/lib/oni:/var/lib/other" }, null));
    }

    [Fact]
    public void Finds_a_colony_in_local_and_cloud_saves_by_name()
    {
        string local = Path.Combine(_root, "save_files", "Base", "Base.sav");
        string cloud = Path.Combine(_root, "cloud_save_files", "123", "Moon", "Moon.sav");
        foreach (string file in new[] { local, cloud })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[] { 1 });
        }
        var dirs = ServerPaths.SaveDirectoriesUnder(new[] { _root }).ToList();

        Assert.Equal(local, ServerPaths.FindSave("Base", dirs));
        Assert.Equal(cloud, ServerPaths.FindSave("Moon.sav", dirs));
        Assert.Null(ServerPaths.FindSave("Missing", dirs));
        Assert.Null(ServerPaths.FindSave("../Base/Base", dirs));
    }

    [Fact]
    public void Newest_save_is_picked_and_a_missing_folder_is_fine()
    {
        string older = Path.Combine(_root, "a.sav"), newer = Path.Combine(_root, "B.SAV");
        File.WriteAllBytes(older, new byte[] { 1 });
        File.WriteAllBytes(newer, new byte[] { 2 });
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-1));

        Assert.Equal(newer, ServerPaths.FindNewestSave(_root));
        Assert.Null(ServerPaths.FindNewestSave(Path.Combine(_root, "nope")));
    }

    [Fact]
    public void Reads_every_steam_library()
    {
        Directory.CreateDirectory(Path.Combine(_root, "steamapps"));
        File.WriteAllText(Path.Combine(_root, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\"0\"\n{\n\t\"path\"\t\t\"C:\\\\Steam\"\n}\n\"1\"\n{\n\t\"path\"\t\t\"/mnt/games\"\n}\n}");

        Assert.Equal(new[] { @"C:\Steam", "/mnt/games" }, ServerPaths.SteamLibraries(_root));
    }

    [Fact]
    public void Sandbox_follows_the_platforms_case_rules()
    {
        string root = Path.Combine(_root, "Saves");
        string? other = PathSandbox.ResolveInsideRoot(root, Path.Combine(_root, "SAVES", "x.sav"));
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), other != null);
    }

    [Theory]
    [InlineData("CON.txt:stream")]
    [InlineData("what?.sav")]
    [InlineData("a|b")]
    public void File_names_are_safe_on_every_platform(string name)
    {
        Assert.False(PathSandbox.IsSafeFileName(name));
    }
}
