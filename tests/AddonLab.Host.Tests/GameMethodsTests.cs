using AddonLab.Host.Ui;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class GameMethodsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_game_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Options_are_the_mmod_folders_next_to_the_game_and_launch_goes_through_steam_with_console_log()
    {
        var steam = Path.Combine(_root, "Steam");
        var mods = Path.Combine(steam, "steamapps", "sourcemods");
        foreach (var m in new[] { "HL2MMod_HL2", "HL2MMod_EP2" })
        {
            Directory.CreateDirectory(Path.Combine(mods, m));
            File.WriteAllText(Path.Combine(mods, m, "gameinfo.txt"), "x");
        }

        File.WriteAllBytes(Path.Combine(steam, "steam.exe"), [0]);
        var game = Path.Combine(mods, "HL2MMod_HL2") + "\\";

        var o = GameMethods.Options(game);
        o.Select(x => (x.Id, x.Available, x.Addons)).Should().Equal(("hl2", true, true), ("ep1", false, false), ("ep2", true, false));

        var exe = GameMethods.SteamExe(game);
        exe.Should().Be(Path.Combine(steam, "steam.exe"));
        var psi = GameMethods.LaunchInfo(exe!, o[2]);
        psi.ArgumentList.Should().Equal("-applaunch", "243730", "-game", Path.Combine(mods, "HL2MMod_EP2"), "-console", "-condebug");

        GameMethods.SteamExe(Path.Combine(_root, "a", "b", "c")).Should().BeNull();
    }
}
