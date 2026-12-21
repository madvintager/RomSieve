using Microsoft.Extensions.DependencyInjection;
using RomSieve.Core.Abstractions;

namespace RomSieve.Core.Services;

/// <summary>
/// Extension methods to register all <c>RomSieve.Core</c> services
/// in the .NET dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRomSieveCore(this IServiceCollection services)
    {
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IConfigurationService, ConfigurationService>();
        services.AddSingleton<ITosecParser, TosecParser>();
        services.AddSingleton<INoIntroRedumpParser, NoIntroRedumpParser>();
        services.AddSingleton<IMameDescriptionParser, MameDescriptionParser>();
        services.AddSingleton<IChecksumService, ChecksumService>();
        services.AddSingleton<ICrcCacheService, CrcCacheService>();
        // Next to the CRC cache, wherever the application or the command line places it
        services.AddSingleton<IDatHeaderCache>(sp => DatHeaderCacheService.NextTo(sp.GetRequiredService<ICrcCacheService>().CachePath));
        services.AddSingleton<IDatService, DatService>();
        services.AddSingleton<IReleaseScoringService, ReleaseScoringService>();
        services.AddSingleton<IGameKeyService, GameKeyService>();
        services.AddSingleton<IFilterEvaluator, FilterEvaluator>();
        services.AddSingleton<IRomFilterService, RomFilterService>();
        services.AddSingleton<IPathOrganizerService, PathOrganizerService>();
        services.AddSingleton<IFrontendPlatformService, FrontendPlatformService>();
        services.AddSingleton<IOpticalCompanionService, OpticalCompanionService>();
        services.AddSingleton<ITorrentReader, TorrentReader>();
        services.AddSingleton<IPatchService, PatchService>();
        services.AddSingleton<IPatchNamingService, PatchNamingService>();
        services.AddSingleton<IPatchLinkService>(sp => new PatchLinkService(
            PatchLinkService.PathNextTo(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()),
            sp.GetRequiredService<IChecksumService>(),
            sp.GetRequiredService<ICrcCacheService>()));
        services.AddSingleton<ITorrentChoiceService>(sp => new TorrentChoiceService(
            TorrentChoiceService.PathNextTo(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()),
            sp.GetRequiredService<IGameKeyService>()));
        services.AddSingleton<IOperationJournalService>(sp => new OperationJournalService(
            OperationJournalService.GetJournalDirectory(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()),
            sp.GetRequiredService<IChecksumService>(),
            sp.GetRequiredService<ICrcCacheService>()));
        services.AddSingleton<ICrashReportService>(sp => new CrashReportService(
            CrashReportService.GetCrashDirectory(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath())));
        services.AddSingleton<ISortProcessorService, SortProcessorService>();
        // The update check owns its HTTP client, created once for the lifetime of the application
        services.AddSingleton<IUpdateCheckService>(_ => new UpdateCheckService(new HttpClient()));
        // Its own HTTP client too (compressed answers, longer time out); the cache next to the CRC cache, wherever the
        // application or the command line places it, and the key next to the configuration file
        services.AddSingleton<IRetroAchievementsService>(sp => new RetroAchievementsService(
            RetroAchievementsService.CachePathNextTo(sp.GetRequiredService<ICrcCacheService>().CachePath),
            RetroAchievementsService.KeyPathNextTo(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()),
            RetroAchievementsService.CreateHttpClient(),
            sp.GetRequiredService<IFrontendPlatformService>(),
            TimeProvider.System));
        // Its own HTTP client as well (no proxy, no redirection followed); the connection next to the configuration file
        services.AddSingleton<IQbittorrentService>(sp => new QbittorrentService(
            QbittorrentService.SettingsPathNextTo(sp.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()),
            QbittorrentService.CreateHttpClient(),
            sp.GetRequiredService<ITorrentReader>()));
        return services;
    }
}
