using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.Core.Tests;

/// <summary>
/// Version of the format of <c>config.json</c> and of the profiles: a file without version or of the current version is
/// read as it is, a file of an earlier version is migrated (format 1 keeps the files missing from the DAT unfiltered),
/// and a file of a later version is read without migration and reported.
/// </summary>
public sealed class ConfigSchemaTests
{
    private static Dictionary<string, object?> Data(params (string Key, object? Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    private static Dictionary<string, object?> Current(params (string Key, object? Value)[] values) =>
        Data([(ConfigSchema.VersionKey, (long)ConfigSchema.CurrentVersion), .. values]);

    [Theory]
    [InlineData("two", 1)]
    [InlineData("2", 2)]
    [InlineData(0L, 1)]
    [InlineData(-3L, 1)]
    [InlineData(1L, 1)]
    [InlineData(2L, 2)]
    [InlineData(7L, 7)]
    public void ReadVersion_ShouldTakeOneForAnUnreadableVersion(object version, int expected)
    {
        ConfigSchema.ReadVersion(Data((ConfigSchema.VersionKey, version))).Should().Be(expected);
        ConfigSchema.ReadVersion(Data((ConfigSchema.VersionKey, null))).Should().Be(1);
    }

    [Fact]
    public void ReadVersion_ShouldTakeTheCurrentOneForAFileWithoutVersion()
    {
        // Every published version writes its version: a file without one was written by hand, in the current format
        ConfigSchema.ReadVersion(Data(("exclude_alternate", true))).Should().Be(ConfigSchema.CurrentVersion);
        ConfigSchema.Migrate(Data()).Should().NotContainKey("filter_not_in_dat", "no migration step runs");
    }

    [Fact]
    public void FileOfFormat1_ShouldKeepTheFilesMissingFromTheDatUnfiltered()
    {
        var migrated = ConfigSchema.Migrate(Data((ConfigSchema.VersionKey, 1L), ("exclude_alternate", true)));

        migrated["filter_not_in_dat"].Should().Be(false);
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 1L))).FilterNotInDat
            .Should().BeFalse("the files missing from the DAT were never filtered before format 2");
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 1L)), new SortSettings { FilterNotInDat = true }).FilterNotInDat
            .Should().BeFalse("the migration decides, whatever the current value");
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 1L), ("filter_not_in_dat", true))).FilterNotInDat
            .Should().BeTrue("a value added by hand is kept");
    }

    [Fact]
    public void NewConfigurationOrFileOfTheCurrentFormat_ShouldFilterTheFilesMissingFromTheDat()
    {
        new SortSettings().FilterNotInDat.Should().BeTrue();
        new FilterConfig().FilterNotInDat.Should().BeTrue();
        SortSettingsSerializer.Read(Data()).FilterNotInDat.Should().BeTrue("a file without version is of the current format");
        SortSettingsSerializer.Read(Current()).FilterNotInDat.Should().BeTrue("a missing key takes its default value");
        SortSettingsSerializer.Read(Current(("filter_not_in_dat", false))).FilterNotInDat.Should().BeFalse();

        var data = new Dictionary<string, object?>();
        SortSettingsSerializer.Write(new SortSettings { FilterNotInDat = false }, data);
        data["filter_not_in_dat"].Should().Be(false);
        SortSettingsSerializer.ToSortConfig(SortSettingsSerializer.Read(data)).Filters.FilterNotInDat.Should().BeFalse();
    }

    [Fact]
    public void FileOfFormat2_ShouldExcludeNoDatCategory()
    {
        const string key = "nointro_excluded_dat_categories";
        var migrated = ConfigSchema.Migrate(Data((ConfigSchema.VersionKey, 2L)));

        migrated[key].Should().BeAssignableTo<IEnumerable<string>>().Which.Should().BeEmpty();
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 2L))).NoIntroExcludedDatCategories
            .Should().BeEmpty("the categories of the DATs were not read before format 3");
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 1L))).NoIntroExcludedDatCategories
            .Should().BeEmpty("a file of format 1 goes through the step of format 3 too");
        SortSettingsSerializer.Read(Data((ConfigSchema.VersionKey, 2L), (key, new List<string> { "Demos" }))).NoIntroExcludedDatCategories
            .Should().Equal(["Demos"], "a value added by hand is kept");
    }

    [Fact]
    public void NewConfigurationOrFileOfTheCurrentFormat_ShouldExcludeTheAddOns()
    {
        const string key = "nointro_excluded_dat_categories";
        new SortSettings().NoIntroExcludedDatCategories.Should().Equal(DatCategory.AddOns);
        new SortSettings().NoIntroExcludeBios.Should().BeFalse();
        new FilterConfig().NoIntroExcludedDatCategories.Should().BeEmpty("a sort without configuration excludes nothing");
        new FilterConfig().NoIntroExcludeBios.Should().BeFalse();
        new SortSettings().NoIntroExcludeUncategorized.Should().BeFalse("the uncategorized games stay kept unless asked");
        new FilterConfig().NoIntroExcludeUncategorized.Should().BeFalse();
        SortSettingsSerializer.Read(Current()).NoIntroExcludeUncategorized.Should().BeFalse();
        SortSettingsSerializer.Read(Data()).NoIntroExcludedDatCategories.Should().Equal(DatCategory.AddOns);
        SortSettingsSerializer.Read(Current()).NoIntroExcludedDatCategories.Should().Equal(DatCategory.AddOns);
        SortSettingsSerializer.Read(Current((key, new List<string>()))).NoIntroExcludedDatCategories.Should().BeEmpty();
        SortSettingsSerializer.Read(Current((key, new List<string> { " Demos ", "demos", "", "Applications" }))).NoIntroExcludedDatCategories
            .Should().Equal(["Demos", "Applications"], "trimmed, without blanks nor duplicates in any case");

        var data = new Dictionary<string, object?>();
        SortSettingsSerializer.Write(
            new SortSettings { NoIntroExcludedDatCategories = ["Demos"], NoIntroExcludeBios = true, NoIntroExcludeUncategorized = true }, data);
        data[key].Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Equal("Demos");
        data["nointro_exclude_bios"].Should().Be(true);
        data["nointro_exclude_uncategorized"].Should().Be(true);
        var filters = SortSettingsSerializer.ToSortConfig(SortSettingsSerializer.Read(data)).Filters;
        filters.NoIntroExcludedDatCategories.Should().Equal("Demos");
        filters.NoIntroExcludeBios.Should().BeTrue();
        filters.NoIntroExcludeUncategorized.Should().BeTrue();
    }

    [Fact]
    public void Migrate_ShouldBringEveryVersionToTheCurrentOneWithoutChangingItsInput()
    {
        for (var version = 1; version <= ConfigSchema.CurrentVersion; version++)
        {
            var data = Data((ConfigSchema.VersionKey, (long)version), ("exclude_alternate", true));

            var migrated = ConfigSchema.Migrate(data);

            ConfigSchema.ReadVersion(migrated).Should().Be(ConfigSchema.CurrentVersion);
            data[ConfigSchema.VersionKey].Should().Be((long)version, "the dictionary of the caller is left as it is");
            data.Should().HaveCount(2);
        }
    }

    [Fact]
    public void Write_ShouldWriteTheCurrentVersionFirst()
    {
        var data = new Dictionary<string, object?>();

        SortSettingsSerializer.Write(new SortSettings(), data);

        data.Keys.First().Should().Be(ConfigSchema.VersionKey);
        data[ConfigSchema.VersionKey].Should().Be(ConfigSchema.CurrentVersion);
    }

    [Fact]
    public void FileOfTheCurrentVersion_ShouldKeepTheCurrentValueOfAMissingOption()
    {
        var baseline = new SortSettings { OneGameOneRom = true, FilterLanguages = true, NoIntroExcludeAlternate = true };

        var settings = SortSettingsSerializer.Read(Current(("exclude_alternate", false)), baseline);

        settings.OneGameOneRom.Should().BeTrue();
        settings.FilterLanguages.Should().BeTrue();
        settings.NoIntroExcludeAlternate.Should().BeTrue("a No-Intro option is not taken from the TOSEC one");
    }

    [Fact]
    public void FileWithoutVersion_ShouldBeReadInTheCurrentFormat()
    {
        var baseline = new SortSettings { OneGameOneRom = true, FilterLanguages = true };

        var settings = SortSettingsSerializer.Read(Data(("exclude_alternate", true)), baseline);

        settings.ExcludeAlternate.Should().BeTrue();
        settings.NoIntroExcludeAlternate.Should().BeFalse("a missing key takes its default value");
        settings.OneGameOneRom.Should().BeTrue("a missing key keeps the current value");
        settings.FilterLanguages.Should().BeTrue();
    }

    [Fact]
    public void TurningThe1G1ROn_ShouldStillTurnTheLanguageFilterOn()
    {
        var settings = SortSettingsSerializer.Read(Current(("one_game_one_rom", true), ("filter_languages", false)));

        settings.OneGameOneRom.Should().BeTrue();
        settings.FilterLanguages.Should().BeTrue();

        var kept = SortSettingsSerializer.Read(
            Current(("one_game_one_rom", true), ("filter_languages", false)), new SortSettings { OneGameOneRom = true });
        kept.FilterLanguages.Should().BeFalse("the 1G1R was already on");
    }

    [Fact]
    public void WrittenSettings_ShouldBeReadBackIdenticallyWithTheirVersion()
    {
        var settings = new SortSettings
        {
            ExcludeAlternate = true,
            NoIntroExcludeAlternate = false,
            MameExcludeAlternateSets = false,
            OneGameOneRom = false
        };
        var data = new Dictionary<string, object?>();
        SortSettingsSerializer.Write(settings, data);

        SortSettingsSerializer.Read(data).Should().BeEquivalentTo(settings, o => o.WithStrictOrdering());
    }

    [Fact]
    public void FileOfALaterVersion_ShouldBeReadWithoutMigrationAndReported()
    {
        var data = Data((ConfigSchema.VersionKey, (long)ConfigSchema.CurrentVersion + 1),
            ("exclude_alternate", true), ("transfer_mode", "zip"), ("an_option_of_the_future", 3L));

        ConfigSchema.IsNewerThanCurrent(data).Should().BeTrue();
        ConfigSchema.Migrate(data).Should().BeEquivalentTo(data);

        var settings = SortSettingsSerializer.Read(data);
        settings.TransferMode.Should().Be(TransferMode.Zip);

        var warning = ConfigSchema.DescribeNewerVersion(data, "config.json");
        warning.Should().NotBeNull();
        warning!.Key.Should().Be("config.newer_version");
        new LocalizationService("fr").Format(warning).Should().Contain("config.json")
            .And.Contain($"format {ConfigSchema.CurrentVersion + 1}")
            .And.Contain($"format {ConfigSchema.CurrentVersion})");
    }

    [Fact]
    public void FileWithoutVersionOrOfTheCurrentVersion_ShouldNotBeReported()
    {
        ConfigSchema.DescribeNewerVersion(Data(), "config.json").Should().BeNull();
        ConfigSchema.DescribeNewerVersion(Current(), "config.json").Should().BeNull();
    }
}
