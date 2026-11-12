using AddonLab.Core.Preservation;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests;

public sealed class PreserveTests : IDisposable
{
    // Fixed zone so the test does not depend on the machine: 12 Nov 2026 12:00 CET = 11:00 UTC.
    // FakeTimeProvider must be started in UTC: TimeProvider.GetLocalNow adds the zone offset to the ticks of
    // GetUtcNow() and would count a non-zero offset twice.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time");
    private static readonly DateTimeOffset Frozen = new(2026, 11, 12, 11, 0, 0, TimeSpan.Zero);

    private readonly string _root;
    private readonly string _custom;
    private readonly FakeTimeProvider _time = new(Frozen);
    private readonly Preserve _preserve;

    public PreserveTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "addonlab_preserve_" + Guid.NewGuid().ToString("N"));
        _custom = Path.Combine(_root, "custom_src");
        Directory.CreateDirectory(_custom);
        _time.SetLocalTimeZone(Zone);
        _preserve = new Preserve(new PreserveOptions(_root, _custom), _time);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Backup(string relative) => Path.Combine(_root, "removed", "prepsano", "20261112", relative);

    [Fact]
    public void File_under_custom_goes_to_dated_folder_with_relative_path_like_srclib()
    {
        var file = Write(@"custom_src\hd_aa_vlastni_povrchy\materials\wood\woodfloor007a.vtf", "old");

        var target = _preserve.MoveAway(file);

        target.Should().Be(Backup(@"hd_aa_vlastni_povrchy\materials\wood\woodfloor007a.vtf"));
        File.Exists(file).Should().BeFalse();
        File.ReadAllText(target!).Should().Be("old");
    }

    [Fact]
    public void File_elsewhere_in_project_goes_to_app_subfolder()
    {
        var file = Write(@"out\app_settings.json", "{}");

        var target = _preserve.MoveAway(file);

        target.Should().Be(Backup(@"_app\out\app_settings.json"));
        File.Exists(target).Should().BeTrue();
    }

    [Theory]
    [InlineData("cs-CZ")]
    [InlineData("de-AT")]
    [InlineData("en-US")]
    [InlineData("ar-SA")]
    public void Collision_appends_time_then_counter_instead_of_overwriting(string culture)
    {
        // Names must not depend on the process culture (ar-SA: non-Gregorian calendar, other digits).
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            CollisionCase();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    private void CollisionCase()
    {
        var rel = @"custom_src\0_fixes\a.vmt";

        var first = _preserve.MoveAway(Write(rel, "1"));
        var second = _preserve.MoveAway(Write(rel, "2"));
        var third = _preserve.MoveAway(Write(rel, "3"));

        first.Should().Be(Backup(@"0_fixes\a.vmt"));
        second.Should().Be(Backup(@"0_fixes\a.vmt") + ".120000");
        third.Should().Be(Backup(@"0_fixes\a.vmt") + ".120000_2");
        new[] { first, second, third }.Select(p => File.ReadAllText(p!)).Should().Equal("1", "2", "3");
    }

    [Fact]
    public void Missing_file_is_nothing_to_preserve()
    {
        _preserve.MoveAway(Path.Combine(_custom, "nope.vmt")).Should().BeNull();
    }

    [Fact]
    public void Keeps_last_write_time()
    {
        var file = Write(@"custom_src\x\t.vtf", "data");
        var stamp = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp);

        var target = _preserve.MoveAway(file);

        File.GetLastWriteTimeUtc(target!).Should().Be(stamp);
    }

    [Fact]
    public void Path_comparison_is_case_insensitive()
    {
        var file = Write(@"custom_src\Materials\A.vmt", "x");

        var target = _preserve.MoveAway(file.ToUpperInvariant());

        target.Should().NotBeNull();
        target!.Should().StartWith(Path.Combine(_root, "removed", "prepsano", "20261112"));
        target.Should().NotContain(Preserve.AppSubfolder);
    }

    [Fact]
    public void Sibling_folder_with_same_prefix_is_not_treated_as_custom()
    {
        // custom_src2 starts with "custom_src" but is not inside it.
        var file = Write(@"custom_src2\a.vmt", "x");

        _preserve.MoveAway(file).Should().Be(Backup(@"_app\custom_src2\a.vmt"));
    }

    [Fact]
    public void Refuses_files_outside_project()
    {
        var outside = Path.Combine(Path.GetTempPath(), "addonlab_outside_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(outside, "x");
        try
        {
            var act = () => _preserve.MoveAway(outside);
            act.Should().Throw<ArgumentException>();
            File.Exists(outside).Should().BeTrue();
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void Refuses_files_already_in_backup()
    {
        var file = Write(@"removed\prepsano\20261112\a.vmt", "x");

        var act = () => _preserve.MoveAway(file);

        act.Should().Throw<ArgumentException>();
        File.Exists(file).Should().BeTrue();
    }

    [Fact]
    public void Day_folder_follows_local_time()
    {
        _time.Advance(TimeSpan.FromHours(13)); // 13 Nov 01:00 local
        var file = Write(@"custom_src\a.vmt", "x");

        _preserve.MoveAway(file).Should().Be(Path.Combine(_root, "removed", "prepsano", "20261113", "a.vmt"));
    }
}
