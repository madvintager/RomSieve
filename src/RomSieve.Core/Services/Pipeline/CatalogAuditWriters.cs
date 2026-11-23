using System.Globalization;
using System.Text;
using System.Text.Json;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Receives an audit of the catalog DAT by DAT, as it goes: a report written to a file (the report of a lot of thousands
/// of DATs is never held in memory as a whole), or the audit kept in memory for the interface.
/// </summary>
internal interface ICatalogAuditWriter : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken);

    Task WriteDatAsync(CatalogAuditDat dat, CancellationToken cancellationToken);

    Task CompleteAsync(CatalogAuditResult result, IReadOnlyList<CatalogSharedRom> sharedRoms, IReadOnlyList<CatalogAuditAnomalyEntry> anomalies, CancellationToken cancellationToken);
}

/// <summary>The DATs of an audit, kept in memory (<see cref="CatalogAuditReport"/>).</summary>
internal sealed class CatalogAuditCollector : ICatalogAuditWriter
{
    private readonly List<CatalogAuditDat> _dats = [];

    public IReadOnlyList<CatalogAuditDat> Dats => _dats;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task WriteDatAsync(CatalogAuditDat dat, CancellationToken cancellationToken)
    {
        _dats.Add(dat);
        return Task.CompletedTask;
    }

    public Task CompleteAsync(CatalogAuditResult result, IReadOnlyList<CatalogSharedRom> sharedRoms, IReadOnlyList<CatalogAuditAnomalyEntry> anomalies, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Values of the report shared by its JSON and CSV forms.</summary>
internal static class CatalogAuditValues
{
    public static string Of(CatalogDuplicateKind kind) => kind switch
    {
        CatalogDuplicateKind.Shared => "shared",
        CatalogDuplicateKind.Split => "split",
        CatalogDuplicateKind.SortedElsewhere => "elsewhere",
        _ => string.Empty
    };

    public static string Of(CatalogAuditAnomaly anomaly) => anomaly switch
    {
        CatalogAuditAnomaly.SeveralEditions => "several_editions",
        CatalogAuditAnomaly.TwoWinnersForOneMedium => "two_winners_for_one_medium",
        _ => string.Empty
    };

    public static string Of(TiebreakCriterion criterion) =>
        criterion == TiebreakCriterion.None ? string.Empty : criterion.ToConfigString();

    // Bytes of a report held before they are written to the file
    public const int FlushThreshold = 1 << 16;
}

/// <summary>
/// The JSON report: the catalog and the options that matter, then each DAT with its numbers and its games, then the ROMs
/// several DATs share, the anomalies and the totals. A field of a game that has nothing to say (no other DAT, no
/// anomaly) is left out.
/// </summary>
/// <param name="oneGameOneRom">Whether 1G1R decided between the releases (<see cref="ReleaseSelector.Is1G1RActive"/>).</param>
internal sealed class JsonCatalogAuditWriter(Stream stream, ILocalizationService i18n, string catalogName, bool oneGameOneRom, bool verifySha1) : ICatalogAuditWriter
{
    private readonly Utf8JsonWriter _json = new(stream, new JsonWriterOptions { Indented = true });

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _json.WriteStartObject();
        _json.WriteString("catalog", catalogName);
        _json.WriteStartObject("settings");
        _json.WriteBoolean("one_game_one_rom", oneGameOneRom);
        _json.WriteBoolean("verify_sha1", verifySha1);
        _json.WriteEndObject();
        _json.WriteStartArray("dats");
        return Task.CompletedTask;
    }

    public async Task WriteDatAsync(CatalogAuditDat dat, CancellationToken cancellationToken)
    {
        _json.WriteStartObject();
        _json.WriteString("name", dat.Name);
        if (dat.RelativePath is not null)
        {
            _json.WriteString("path", dat.RelativePath.Replace('\\', '/'));
        }

        _json.WriteString("convention", dat.Convention.ToConfigString());
        _json.WriteNumber("games", dat.Games.Count);
        _json.WriteNumber("kept", dat.KeptCount);
        _json.WriteNumber("excluded", dat.ExcludedCount);
        _json.WriteNumber("duplicate", dat.DuplicateCount);
        _json.WriteNumber("games_sorted_elsewhere", dat.SortedElsewhereCount);
        _json.WriteNumber("games_split", dat.SplitCount);
        _json.WriteNumber("anomalies", dat.AnomalyCount);
        _json.WriteStartObject("reasons");
        foreach (var (key, count) in dat.ReasonCounts)
        {
            _json.WriteNumber(key, count);
        }

        _json.WriteEndObject();
        _json.WriteStartObject("eliminated_by");
        foreach (var (criterion, count) in dat.CriterionCounts)
        {
            _json.WriteNumber(criterion.ToConfigString(), count);
        }

        _json.WriteEndObject();
        _json.WriteStartArray("games");
        foreach (var game in dat.Games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteGame(game);
            if (_json.BytesPending > CatalogAuditValues.FlushThreshold)
            {
                await _json.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        _json.WriteEndArray();
        _json.WriteEndObject();
        await _json.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private void WriteGame(CatalogAuditGame game)
    {
        _json.WriteStartObject();
        _json.WriteString("game", game.Game);
        _json.WriteString("title", game.Title);
        _json.WriteString("game_key", game.GameKeyText);
        _json.WriteNumber("roms", game.RomCount);
        _json.WriteNumber("size_bytes", game.SizeBytes);
        _json.WriteString("version", game.Version);
        _json.WriteString("publisher", game.Publisher);
        _json.WriteString("date", game.Date);
        _json.WriteString("system", game.System);
        _json.WriteString("country", game.Country);
        _json.WriteString("language", game.Language);
        _json.WriteString("dump_status", game.DumpStatus);
        _json.WriteString("status", game.Status.ToValueString());
        _json.WriteString("status_reason", game.StatusReason is null ? string.Empty : i18n.Format(game.StatusReason));
        _json.WriteString("status_reason_key", game.StatusReason?.Key ?? string.Empty);
        _json.WriteBoolean("is_1g1r_winner", game.Is1G1RWinner);
        _json.WriteString("winner", game.Winner);
        _json.WriteString("eliminated_by", CatalogAuditValues.Of(game.EliminatedBy));
        WriteNames("sorted_with", game.SortedWith);
        WriteNames("also_in", game.AlsoIn);
        if (game.Duplicate != CatalogDuplicateKind.None)
        {
            _json.WriteString("duplicate", CatalogAuditValues.Of(game.Duplicate));
        }

        WriteNames("same_dat_games", game.SameDatGames);
        if (game.Anomaly != CatalogAuditAnomaly.None)
        {
            _json.WriteString("anomaly", CatalogAuditValues.Of(game.Anomaly));
        }

        _json.WriteEndObject();
    }

    // A list of names, left out when empty
    private void WriteNames(string property, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return;
        }

        _json.WriteStartArray(property);
        foreach (var name in names)
        {
            _json.WriteStringValue(name);
        }

        _json.WriteEndArray();
    }

    public async Task CompleteAsync(CatalogAuditResult result, IReadOnlyList<CatalogSharedRom> sharedRoms, IReadOnlyList<CatalogAuditAnomalyEntry> anomalies, CancellationToken cancellationToken)
    {
        _json.WriteEndArray();
        _json.WriteStartArray("shared_roms");
        foreach (var shared in sharedRoms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _json.WriteStartObject();
            _json.WriteNumber("size_bytes", shared.Size);
            _json.WriteString("crc32", shared.Crc);
            _json.WriteStartArray("games");
            foreach (var occurrence in shared.Games)
            {
                _json.WriteStartObject();
                _json.WriteString("dat", occurrence.Dat);
                _json.WriteString("game", occurrence.Game);
                _json.WriteString("rom", occurrence.Rom);
                _json.WriteString("sorted_with", occurrence.SortedWith);
                _json.WriteEndObject();
            }

            _json.WriteEndArray();
            _json.WriteEndObject();
            if (_json.BytesPending > CatalogAuditValues.FlushThreshold)
            {
                await _json.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        _json.WriteEndArray();
        _json.WriteStartArray("anomalies");
        foreach (var anomaly in anomalies)
        {
            _json.WriteStartObject();
            _json.WriteString("dat", anomaly.Dat);
            _json.WriteString("game_key", CatalogAuditGame.ReadableKey(anomaly.GameKey));
            _json.WriteString("anomaly", CatalogAuditValues.Of(anomaly.Kind));
            WriteNames("winners", anomaly.Winners);
            _json.WriteEndObject();
        }

        _json.WriteEndArray();
        _json.WriteStartObject("summary");
        _json.WriteNumber("dats", result.DatCount);
        _json.WriteNumber("games", result.GameCount);
        _json.WriteNumber("kept", result.KeptCount);
        _json.WriteNumber("excluded", result.ExcludedCount);
        _json.WriteNumber("duplicate", result.DuplicateCount);
        _json.WriteNumber("shared_roms", result.SharedRomCount);
        _json.WriteNumber("games_sorted_elsewhere", result.GamesSortedElsewhere);
        _json.WriteNumber("games_split", result.GamesSplit);
        _json.WriteNumber("anomalies", result.AnomalyCount);
        _json.WriteStartObject("reasons");
        foreach (var (key, count) in result.ReasonCounts)
        {
            _json.WriteNumber(key, count);
        }

        _json.WriteEndObject();
        _json.WriteString("timestamp", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        _json.WriteEndObject();
        _json.WriteEndObject();
        await _json.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _json.DisposeAsync();
}

/// <summary>
/// The CSV report: one line per game of each DAT, the lists of DATs and of games joined by <c> | </c>. The ROMs several
/// DATs share and the anomalies are only detailed in the JSON report; their columns say which games they concern.
/// </summary>
internal sealed class CsvCatalogAuditWriter(Stream stream, ILocalizationService i18n) : ICatalogAuditWriter
{
    internal static readonly string[] Headers =
    [
        "dat", "game", "title", "game_key", "roms", "size_bytes", "version", "publisher", "date", "system", "country",
        "language", "dump_status", "status", "status_reason", "status_reason_key", "is_1g1r_winner", "winner",
        "eliminated_by", "sorted_with", "also_in", "duplicate", "same_dat_games", "anomaly"
    ];

    private const string ListSeparator = " | ";

    private readonly StreamWriter _writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), CatalogAuditValues.FlushThreshold);

    public Task StartAsync(CancellationToken cancellationToken) => _writer.WriteLineAsync(string.Join(";", Headers).AsMemory(), cancellationToken);

    public async Task WriteDatAsync(CatalogAuditDat dat, CancellationToken cancellationToken)
    {
        foreach (var game in dat.Games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] row =
            [
                SortProcessorService.EscapeCsv(dat.Name),
                SortProcessorService.EscapeCsv(game.Game),
                SortProcessorService.EscapeCsv(game.Title),
                SortProcessorService.EscapeCsv(game.GameKeyText),
                game.RomCount.ToString(CultureInfo.InvariantCulture),
                game.SizeBytes.ToString(CultureInfo.InvariantCulture),
                SortProcessorService.EscapeCsv(game.Version),
                SortProcessorService.EscapeCsv(game.Publisher),
                SortProcessorService.EscapeCsv(game.Date),
                SortProcessorService.EscapeCsv(game.System),
                SortProcessorService.EscapeCsv(game.Country),
                SortProcessorService.EscapeCsv(game.Language),
                SortProcessorService.EscapeCsv(game.DumpStatus),
                game.Status.ToValueString(),
                SortProcessorService.EscapeCsv(game.StatusReason is null ? string.Empty : i18n.Format(game.StatusReason)),
                SortProcessorService.EscapeCsv(game.StatusReason?.Key ?? string.Empty),
                game.Is1G1RWinner.ToString(),
                SortProcessorService.EscapeCsv(game.Winner),
                CatalogAuditValues.Of(game.EliminatedBy),
                SortProcessorService.EscapeCsv(string.Join(ListSeparator, game.SortedWith)),
                SortProcessorService.EscapeCsv(string.Join(ListSeparator, game.AlsoIn)),
                CatalogAuditValues.Of(game.Duplicate),
                SortProcessorService.EscapeCsv(string.Join(ListSeparator, game.SameDatGames)),
                CatalogAuditValues.Of(game.Anomaly)
            ];
            await _writer.WriteLineAsync(string.Join(";", row).AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    public Task CompleteAsync(CatalogAuditResult result, IReadOnlyList<CatalogSharedRom> sharedRoms, IReadOnlyList<CatalogAuditAnomalyEntry> anomalies, CancellationToken cancellationToken) =>
        _writer.FlushAsync(cancellationToken);

    public ValueTask DisposeAsync() => _writer.DisposeAsync();
}
