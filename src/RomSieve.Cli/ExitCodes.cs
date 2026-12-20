namespace RomSieve.Cli;

/// <summary>Exit codes of the command line, documented in docs/en/command-line.md and docs/fr/command-line.md.</summary>
public static class ExitCodes
{
    /// <summary>The command succeeded.</summary>
    public const int Success = 0;

    /// <summary>Unexpected error.</summary>
    public const int UnexpectedError = 1;

    /// <summary>Invalid arguments: unknown option, missing or invalid value, incompatible options.</summary>
    public const int InvalidArguments = 2;

    /// <summary>Invalid configuration: configuration file or profile missing or unreadable, source, DAT or destination not found, torrent unreadable or MAME DAT for the choice of its files, destination overlapping the source, pattern that starts with the quarantine or the marker, pattern of the patched versions that would leave the destination, RetroAchievements update without a key or without a system to download, address or API key of qBittorrent that cannot be one, folder it cannot download to.</summary>
    public const int InvalidConfiguration = 3;

    /// <summary>The run ended, but some files are in error, an export failed, no file of a torrent is chosen, some operations could not be undone, some items of the quarantine could not be deleted, or a RetroAchievements update failed or was refused (key refused, server that asks to wait, server error, no answer), or qBittorrent was not reached, refused, or renamed some of the files chosen.</summary>
    public const int CompletedWithErrors = 4;

    /// <summary>The run, or a RetroAchievements update, was cancelled (Ctrl+C).</summary>
    public const int Cancelled = 5;

    /// <summary>A destructive operation needs a confirmation: <c>--yes</c> (also to empty the quarantine, to rename patches or to send a choice to qBittorrent), or <c>--append</c> / <c>--purge --yes</c> for a non-empty destination.</summary>
    public const int ConfirmationRequired = 6;

    /// <summary>There is no sort to undo.</summary>
    public const int NothingToUndo = 7;
}
