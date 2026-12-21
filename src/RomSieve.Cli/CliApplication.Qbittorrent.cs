using System.CommandLine;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.Cli;

// torrent --qbittorrent: the files chosen are checked in qBittorrent, which downloads them once the user starts the torrent
public sealed partial class CliApplication
{
    private readonly Option<bool> _qbittorrentOption = new("--qbittorrent");
    private readonly Option<string?> _qbittorrentUrlOption = new("--qbittorrent-url");
    private readonly Option<string?> _savePathOption = new("--save-path");
    private readonly Option<bool> _keepCheckedOption = new("--keep-checked");
    private readonly Option<bool> _replaceCheckedOption = new("--replace-checked");

    /// <summary>Environment variable of the API key of qBittorrent, which takes precedence over the file of its connection.</summary>
    internal const string QbittorrentKeyVariable = "ROMSIEVE_QBITTORRENT_API_KEY";

    /// <summary>Test hook: answers in place of qBittorrent.</summary>
    internal HttpMessageHandler? QbittorrentHandler { get; init; }

    private void AddQbittorrentOptions(Command command)
    {
        _qbittorrentOption.Description = Tr("cli.option_qbittorrent");
        _qbittorrentUrlOption.Description = Tr("cli.option_qbittorrent_url", ("address", QbittorrentConnection.DefaultAddress), ("variable", QbittorrentKeyVariable));
        _qbittorrentUrlOption.HelpName = Tr("cli.help_address");
        _savePathOption.Description = Tr("cli.option_save_path");
        _savePathOption.HelpName = Tr("cli.help_directory");
        _keepCheckedOption.Description = Tr("cli.option_keep_checked");
        _replaceCheckedOption.Description = Tr("cli.option_replace_checked");
        command.Add(_qbittorrentOption);
        command.Add(_qbittorrentUrlOption);
        command.Add(_savePathOption);
        command.Add(_keepCheckedOption);
        command.Add(_replaceCheckedOption);
        command.Add(_yesOption);
    }

    /// <summary>Refuses (code 2) the options of qBittorrent without <c>--qbittorrent</c>, and the two opposite ones together.</summary>
    private int? CheckQbittorrentOptions(ParseResult parseResult)
    {
        var keep = parseResult.GetValue(_keepCheckedOption);
        var replace = parseResult.GetValue(_replaceCheckedOption);
        if (!parseResult.GetValue(_qbittorrentOption)
            && (keep || replace || parseResult.GetValue(_yesOption)
                || parseResult.GetValue(_qbittorrentUrlOption) is not null || parseResult.GetValue(_savePathOption) is not null))
        {
            return Fail(ExitCodes.InvalidArguments, Tr("cli.qbittorrent_option_alone"));
        }

        return keep && replace ? Fail(ExitCodes.InvalidArguments, Tr("cli.qbittorrent_keep_or_replace")) : null;
    }

    /// <summary>
    /// The connection asked: the address of <c>--qbittorrent-url</c>, otherwise the one kept, otherwise the one of
    /// qBittorrent on this computer. The key comes from <see cref="QbittorrentKeyVariable"/>, otherwise from the file, for
    /// the address it was kept with alone: another server never receives it. Never from an option (it would stay in the
    /// history of the shell), and the command line keeps none.
    /// </summary>
    private (QbittorrentConnection? Connection, int ExitCode) ReadQbittorrentConnection(ParseResult parseResult, IQbittorrentService qbittorrent)
    {
        var kept = qbittorrent.LoadConnection();
        try
        {
            var connection = QbittorrentConnection.Create(
                parseResult.GetValue(_qbittorrentUrlOption) ?? kept?.ToString() ?? QbittorrentConnection.DefaultAddress,
                ReadEnvironmentVariable(QbittorrentKeyVariable));
            return (connection.ApiKey is null && kept?.Address == connection.Address ? kept : connection, ExitCodes.Success);
        }
        catch (QbittorrentException ex)
        {
            return (null, FailQbittorrent(ex));
        }
    }

    /// <summary>
    /// Shows what sending the choice to qBittorrent would change, then sends it with <c>--yes</c>. Both are written even
    /// with <c>--quiet</c>.
    /// </summary>
    private async Task<int> SendToQbittorrentAsync(
        ParseResult parseResult,
        IQbittorrentService qbittorrent,
        QbittorrentConnection connection,
        TorrentSelectionResult selection,
        string? destinationDir,
        CancellationToken cancellationToken)
    {
        if (connection.SendsApiKeyInClear)
        {
            WriteLine(Tr("qbittorrent.key_in_clear"));
        }

        QbittorrentPreview preview;
        try
        {
            preview = await qbittorrent.PrepareAsync(connection, selection, cancellationToken);
        }
        catch (QbittorrentException ex)
        {
            return FailQbittorrent(ex);
        }

        var confirmed = parseResult.GetValue(_yesOption);
        var savePath = parseResult.GetValue(_savePathOption);
        // Without other files checked, both choices do the same
        bool? keepChecked = parseResult.GetValue(_keepCheckedOption) ? true
            : parseResult.GetValue(_replaceCheckedOption) || !preview.NeedsChoice ? false
            : null;
        var hasChanges = keepChecked is not { } asked || preview.HasChanges(asked);
        var folder = preview.Folder;
        if (savePath is not null && preview.IsNew && qbittorrent.CheckSavePath(preview, savePath, destinationDir) is null)
        {
            try
            {
                folder = await qbittorrent.FindFolderAsync(preview, savePath, cancellationToken);
            }
            catch (QbittorrentException ex)
            {
                return FailQbittorrent(ex);
            }
        }

        WriteQbittorrentPreview(preview, connection, savePath, keepChecked, hasChanges, folder);
        if (qbittorrent.CheckSavePath(preview, savePath, destinationDir) is { } savePathProblem)
        {
            return Fail(ExitCodes.InvalidConfiguration, _localization.Format(savePathProblem));
        }

        if (keepChecked is not { } keep)
        {
            WriteNotFound(preview.NotFound);
            return Fail(ExitCodes.InvalidArguments, Tr("cli.qbittorrent_needs_choice"));
        }

        if (hasChanges && !confirmed)
        {
            WriteNotFound(preview.NotFound);
            return Fail(ExitCodes.ConfirmationRequired, Tr("cli.qbittorrent_requires_yes"));
        }

        QbittorrentResult result;
        try
        {
            // Without anything to change, qBittorrent is only read again
            result = await qbittorrent.ApplyAsync(
                preview, new QbittorrentSendOptions(parseResult.GetValue(_torrentOption)!, keep, savePath, destinationDir), cancellationToken);
        }
        catch (QbittorrentException ex)
        {
            var exitCode = FailQbittorrent(ex);
            WriteError(_localization.Format(ex.Consequence));
            return exitCode;
        }

        if (result.HasChanged)
        {
            WriteFiles("qbittorrent.sent", result.ToDownload);
            WriteLine(Tr(result.WasStopped ? "qbittorrent.sent_was_stopped" : "qbittorrent.sent_stopped"));
        }
        else
        {
            WriteLine(Tr("qbittorrent.nothing_to_change"));
        }

        WriteNotFound(result.NotFound);
        return result.NotFound.Count == 0 ? ExitCodes.Success : Fail(ExitCodes.CompletedWithErrors, Tr("qbittorrent.check_by_hand"));
    }

    /// <param name="keepChecked">What becomes of the other files checked; <c>null</c> when the user has still to say it.</param>
    // The folder the files wait in, and a folder qBittorrent does not see, which a container may keep to itself
    private void WriteFolder(QbittorrentFolder? folder)
    {
        if (folder?.IncompletePath is { } incomplete)
        {
            WriteLine("  " + Tr("qbittorrent.preview_incomplete", ("incomplete", incomplete), ("path", folder.Path)));
        }

        if (folder is { IsMissing: true })
        {
            WriteLine("  " + Tr("qbittorrent.preview_folder_missing", ("path", folder.Path)));
        }
    }

    /// <param name="folder">Where the files go; <c>null</c> when it is not known.</param>
    private void WriteQbittorrentPreview(QbittorrentPreview preview, QbittorrentConnection connection, string? savePath, bool? keepChecked, bool hasChanges, QbittorrentFolder? folder)
    {
        WriteLine(Tr("qbittorrent.preview_server", ("version", preview.Server.Version), ("address", connection.ToString())));
        if (preview.Torrent is not { } torrent)
        {
            WriteLine("  " + Tr("qbittorrent.preview_new", ("path", savePath ?? preview.Server.DefaultSavePath)));
            WriteFolder(folder);
            WriteFiles("qbittorrent.preview_to_check", preview.ToCheck, "  ");
            return;
        }

        var state = !torrent.IsRunning ? "qbittorrent.preview_stopped"
            : hasChanges ? "qbittorrent.preview_running_to_stop"
            : "qbittorrent.preview_running";
        WriteLine("  " + Tr(state, ("path", torrent.SavePath)));
        if (savePath is not null)
        {
            WriteLine("  " + Tr("cli.qbittorrent_save_path_ignored"));
        }

        WriteFolder(folder);

        WriteFiles("qbittorrent.preview_to_check", preview.ToCheck, "  ");
        WriteFiles("qbittorrent.preview_already_checked", preview.AlreadyChecked, "  ");
        if (preview.NeedsChoice)
        {
            var others = keepChecked switch
            {
                true => "qbittorrent.preview_others_kept",
                false => "qbittorrent.preview_others_unchecked",
                _ => "qbittorrent.preview_others"
            };
            WriteFiles(others, preview.OthersChecked, "  ");
            if (preview.UnknownChecked.Count > 0)
            {
                WriteFiles("qbittorrent.preview_others_unknown", preview.UnknownChecked, "    ");
            }

            if (preview.OwnedChecked.Count > 0)
            {
                WriteFiles("qbittorrent.preview_others_owned", preview.OwnedChecked, "    ");
            }
        }

        if (keepChecked is { } keep)
        {
            WriteFiles("qbittorrent.preview_total", preview.Total(keep), "  ");
        }
        else
        {
            WriteFiles("cli.qbittorrent_total_keep", preview.Total(keepChecked: true), "  ");
            WriteFiles("cli.qbittorrent_total_replace", preview.Total(keepChecked: false), "  ");
        }
    }

    private void WriteFiles(string key, QbittorrentFiles files, string indent = "") =>
        WriteLine(indent + _localization.Format(LocalizedMessage.Create(key, ("count", files.Count), ("size", SizeFormatting.ToMessage(files.Size)))));

    /// <summary>Names the files chosen that qBittorrent renamed, all of them: the user has to check them by hand.</summary>
    private void WriteNotFound(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        WriteLine(Tr("qbittorrent.not_found", ("count", paths.Count)));
        foreach (var path in paths)
        {
            WriteLine("  " + path);
        }
    }

    /// <summary>
    /// Says why qBittorrent was not reached or refused, with the option and the variable where the reason speaks of an
    /// address or of a key to type.
    /// </summary>
    private int FailQbittorrent(QbittorrentException exception)
    {
        var exitCode = Fail(
            exception.Problem switch
            {
                QbittorrentProblem.InvalidAddress or QbittorrentProblem.InvalidApiKey or QbittorrentProblem.InvalidSavePath => ExitCodes.InvalidConfiguration,
                QbittorrentProblem.Cancelled => ExitCodes.Cancelled,
                _ => ExitCodes.CompletedWithErrors
            },
            _localization.Format(exception.Reason));
        if (exception.Problem is QbittorrentProblem.InvalidAddress or QbittorrentProblem.InvalidApiKey
            or QbittorrentProblem.NothingListens or QbittorrentProblem.UnknownHost or QbittorrentProblem.NoAnswer
            or QbittorrentProblem.Redirected or QbittorrentProblem.OtherProgram or QbittorrentProblem.NotSecure
            or QbittorrentProblem.AccessRefused or QbittorrentProblem.ApiKeyRefused or QbittorrentProblem.AddressRefused)
        {
            WriteError(Tr("cli.qbittorrent_connection_hint", ("variable", QbittorrentKeyVariable)));
        }

        return exitCode;
    }
}
