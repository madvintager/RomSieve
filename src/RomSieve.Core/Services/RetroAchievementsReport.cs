using System.Globalization;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// What the interface and the command line say of the RetroAchievements data, the same way: the systems an update asks
/// for, the name of a system, the dates, and what an update did. Messages only, translated where they are shown.
/// </summary>
public static class RetroAchievementsReport
{
    /// <summary>Format of a date of the data, the same in every language.</summary>
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>Format of a date and time of the data (the end of a wait the server asked for).</summary>
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm";

    /// <summary>
    /// The systems an update asks for the DATs of a sort, in increasing order: those of their No-Intro DATs alone (a TOSEC
    /// DAT of a platform RetroAchievements knows asks for nothing), among the systems RomSieve computes the hashes of.
    /// </summary>
    public static IReadOnlyList<int> WantedSystems(
        IEnumerable<(string Name, NamingConvention Convention)> dats,
        IFrontendPlatformService platforms,
        IReadOnlyCollection<int> supported)
    {
        ArgumentNullException.ThrowIfNull(dats);
        ArgumentNullException.ThrowIfNull(platforms);
        ArgumentNullException.ThrowIfNull(supported);
        return [.. dats
            .Where(dat => dat.Convention == NamingConvention.NoIntro)
            .Select(dat => platforms.FindRetroAchievements(dat.Name, dat.Convention))
            .Where(system => system is { IsSupported: true })
            .SelectMany(system => system!.Ids)
            .Where(supported.Contains)
            .Distinct()
            .Order()];
    }

    /// <summary>
    /// The name of a system: that of the first DAT of the first platform of the frontend table that has it, or
    /// « System <i>n</i> » for a system no platform has.
    /// </summary>
    public static string SystemName(int id, IFrontendPlatformService platforms, ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(platforms);
        ArgumentNullException.ThrowIfNull(localization);
        return platforms.Platforms.FirstOrDefault(p => p.RetroAchievements?.Ids.Contains(id) == true && p.DatNames.Count > 0)?.DatNames[0]
            ?? localization.Tr("retroachievements.system_unknown", ("id", id));
    }

    /// <summary>A date of the data in the local time of the user.</summary>
    public static string FormatDate(DateTimeOffset time) => time.ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>A date and time of the data in the local time of the user.</summary>
    public static string FormatDateTime(DateTimeOffset time) => time.ToLocalTime().ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// What an update did: the systems downloaded and up to date, those that failed, or why it stopped. Never holds the
    /// key of the user.
    /// </summary>
    /// <param name="result">The result of the update.</param>
    /// <param name="systemName">The name of a system (<see cref="SystemName"/>).</param>
    /// <param name="cachePath">The cache, named when it could not be written.</param>
    /// <param name="now">The time of the end of the update, given as the end of a wait the server did not date.</param>
    public static LocalizedMessage Describe(RetroAchievementsUpdateResult result, Func<int, string> systemName, string cachePath, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(systemName);
        var failed = result.Systems.Where(s => s.Status == RetroAchievementsSystemStatus.Failed).Select(s => systemName(s.SystemId)).ToList();
        return result.Stop switch
        {
            RetroAchievementsUpdateStop.KeyRefused => LocalizedMessage.Create("retroachievements.result_key_refused"),
            RetroAchievementsUpdateStop.TooManyRequests or RetroAchievementsUpdateStop.RetryLater => LocalizedMessage.Create(
                "retroachievements.result_retry_after",
                ("date", FormatDateTime(result.Data.RetryAfter ?? now))),
            RetroAchievementsUpdateStop.ServerError => LocalizedMessage.Create("retroachievements.result_server_error", ("status", result.HttpStatus ?? 0)),
            RetroAchievementsUpdateStop.NetworkError => LocalizedMessage.Create("retroachievements.result_network_error"),
            RetroAchievementsUpdateStop.CacheNotWritten => LocalizedMessage.Create("retroachievements.result_cache_not_written", ("path", cachePath)),
            RetroAchievementsUpdateStop.Cancelled => LocalizedMessage.Create("retroachievements.result_cancelled"),
            _ when failed.Count > 0 => LocalizedMessage.Create("retroachievements.result_failed", ("systems", string.Join(", ", failed))),
            _ => LocalizedMessage.Create(
                "retroachievements.result_done",
                ("downloaded", LocalizedMessage.Count("retroachievements.downloaded", result.Systems.Count(s => s.Status == RetroAchievementsSystemStatus.Downloaded))),
                ("up_to_date", LocalizedMessage.Count("retroachievements.up_to_date", result.Systems.Count(s => s.Status == RetroAchievementsSystemStatus.UpToDate))))
        };
    }
}
