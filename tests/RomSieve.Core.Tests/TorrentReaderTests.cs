using System.Security.Cryptography;
using System.Text;
using CsCheck;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// Reading of the files of a <c>.torrent</c> (<see cref="TorrentReader"/>): every file numbered in the order of the torrent
/// with the padding ones, the forms of the format, and an untrusted file refused with a <see cref="TorrentReadException"/>
/// and nothing else. A counterexample of a property (CsCheck prints its seed) becomes a unit test here.
/// </summary>
public sealed class TorrentReaderTests : IDisposable
{
    private readonly TempDirectoryFixture _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private static TorrentFileList Read(byte[] torrent, TorrentReader? reader = null)
    {
        using var stream = new MemoryStream(torrent);
        return (reader ?? new TorrentReader()).Read(stream);
    }

    private static string ReasonOf(byte[] torrent, TorrentReader? reader = null) =>
        FluentActions.Invoking(() => Read(torrent, reader)).Should().Throw<TorrentReadException>().Which.Reason.Key;

    private static string ReasonOf(string bencode) => ReasonOf(Encoding.Latin1.GetBytes(bencode));

    [Fact]
    public void SeveralFiles_ShouldKeepTheirOrderAndNumbers()
    {
        var path = _tmp.WriteBytes("set.torrent", Encode(Torrent(
            "Some Set",
            File("Zelda (USA).7z", 300),
            File("SBI/Alpha (Europe).sbi", 452),
            File("Alpha (Europe)/Alpha (Europe).cue", 100))));

        var list = new TorrentReader().Read(path);

        list.Name.Should().Be("Some Set");
        list.IsSingleFile.Should().BeFalse();
        list.TotalSize.Should().Be(852);
        list.Files.Select(f => (f.Number, f.FullPath, f.Size)).Should().Equal(
            (1, "Zelda (USA).7z", 300),
            (2, "SBI/Alpha (Europe).sbi", 452),
            (3, "Alpha (Europe)/Alpha (Europe).cue", 100));
        list.Files.Should().OnlyContain(f => f.HasUsablePath && !f.IsPadding);
    }

    [Fact]
    public void SingleFile_ShouldBeNamedAfterTheTorrent()
    {
        var list = Read(Encode(WithInfo(Dict(("length", 5_000_000_000L), ("name", "Alpha (USA).iso"), ("pieces", new byte[20])))));

        list.IsSingleFile.Should().BeTrue();
        list.TotalSize.Should().Be(5_000_000_000);
        list.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Number = 1, FullPath = "Alpha (USA).iso", Size = 5_000_000_000 });
    }

    [Fact]
    public void PaddingFiles_ShouldCountInTheNumbersButNotInTheSize()
    {
        var list = Read(Encode(Torrent(
            "Padded",
            File("a.zip", 10),
            File(".____padding_file/0", 16374, attr: "p"),
            File("b.zip", 20, attr: "x"),
            File("_____padding_file_0_if you see this file", 16364),
            File("c.zip", 30))));

        list.Files.Where(f => f.IsPadding).Select(f => f.Number).Should().Equal(2, 4);
        list.Files.Single(f => f.FullPath == "c.zip").Number.Should().Be(5);
        list.TotalSize.Should().Be(60);
    }

    [Fact]
    public void HybridTorrent_ShouldBeReadThroughItsVersion1List()
    {
        var torrent = Torrent("Hybrid", File("a.zip", 10), File("b.zip", 20));
        var info = (Dictionary<string, object>)torrent["info"];
        info["meta version"] = 2;
        info["file tree"] = Dict(("a.zip", Dict(("", Dict(("length", 10))))));

        Read(Encode(torrent)).Files.Select(f => f.FullPath).Should().Equal("a.zip", "b.zip");
    }

    // Identifiers computed apart, by the hashlib of Python on the bytes of "info"
    [Theory]
    [InlineData("d4:infod6:lengthi5e4:name1:aee", "525ba536945d8397fa2c220c63629c0325ffde36")]
    [InlineData("d8:announce3:abc4:infod6:lengthi5e4:name1:ae8:url-listl3:abcee", "525ba536945d8397fa2c220c63629c0325ffde36")]          // keys before and after
    [InlineData("d4:infod4:name1:a6:lengthi5e1:zi1eee", "b991a6bac4f13c0eb617bdc48812d3279c3fa4c1")]                                       // keys out of order
    [InlineData("d4:infod9:file treed1:ad0:d6:lengthi5eeee5:filesld6:lengthi5e4:pathl1:aeee12:meta versioni2e4:name1:hee", "b34e05d70e07a68e0cd9a1d084f50033f29f5fb3")] // hybrid
    public void InfoHash_ShouldBeThatOfTheBytesWritten(string torrent, string expected) =>
        Read(Encoding.ASCII.GetBytes(torrent)).InfoHashV1.Should().Be(expected);

    [Fact]
    public void InfoHash_ShouldCoverAnInfoLongerThanTheBuffers()
    {
        var torrent = "d1:a70000:" + new string('x', 70_000) + "4:infod6:lengthi5e4:name1:a6:pieces300000:" + new string('A', 300_000) + "ee";

        Read(Encoding.ASCII.GetBytes(torrent)).InfoHashV1.Should().Be("4e21c019a763598613bd4879a01dec471230db3b");
    }

    [Fact]
    public void InfoHash_ShouldBeReadFromAStreamThatGivesFewBytesAtATime()
    {
        using var stream = new TricklingStream(Encoding.ASCII.GetBytes("d8:announce3:abc4:infod6:lengthi5e4:name1:aee"));

        new TorrentReader().Read(stream).InfoHashV1.Should().Be("525ba536945d8397fa2c220c63629c0325ffde36");
    }

    [Fact]
    public void TorrentCutShortWhileItIsRead_ShouldBeRefused()
    {
        using var stream = new TricklingStream(Encoding.ASCII.GetBytes("d4:infod6:lengthi5e4:name1:aee")) { IsCutOnceReadAgain = true };

        FluentActions.Invoking(() => new TorrentReader().Read(stream)).Should().Throw<TorrentReadException>()
            .Which.Reason.Key.Should().Be("torrent.damaged");
    }

    /// <summary>Gives three bytes at a time at most and, when asked, nothing more once its position is set back.</summary>
    private sealed class TricklingStream(byte[] content) : MemoryStream(content)
    {
        private bool _isReadAgain;

        public bool IsCutOnceReadAgain { get; init; }

        public override long Position
        {
            get => base.Position;
            set
            {
                // Set to 0 first, once the first byte is looked at
                _isReadAgain = value > 0;
                base.Position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            IsCutOnceReadAgain && _isReadAgain ? 0 : base.Read(buffer, offset, Math.Min(count, 3));
    }

    [Fact]
    public void Version2Alone_ShouldBeRefusedAsSuch()
    {
        var torrent = WithInfo(Dict(("file tree", Dict(("a.zip", Dict(("", Dict(("length", 10))))))), ("meta version", 2), ("name", "New")));

        ReasonOf(Encode(torrent)).Should().Be("torrent.version_2_only");
    }

    [Fact]
    public void Utf8Names_ShouldPrevailOverThoseOfAnotherCodePage()
    {
        var file = File("x", 10);
        file["path"] = new object[] { new byte[] { (byte)'P', 0xE9, (byte)'.', (byte)'z' } };
        file["path.utf-8"] = new object[] { "Pé.z" };
        var torrent = Torrent("plain", file);
        ((Dictionary<string, object>)torrent["info"])["name.utf-8"] = "Pokémon";

        var list = Read(Encode(torrent));

        list.Name.Should().Be("Pokémon");
        list.Files.Single().FullPath.Should().Be("Pé.z");
    }

    [Theory]
    [InlineData("..", "a.zip")]
    [InlineData("a", "..", "..", "b.zip")]
    [InlineData("", "a.zip")]
    [InlineData(".", "a.zip")]
    [InlineData("a/b.zip")]
    [InlineData("a\\b.zip")]
    [InlineData("C:", "a.zip")]
    [InlineData("a", "C:b.zip")]
    [InlineData("a\0.zip")]
    [InlineData("a.zip\nb.zip")]
    public void UnsafePath_ShouldBeListedButNeverUsed(params string[] segments)
    {
        var file = File("x", 10);
        file["path"] = segments.Cast<object>().ToArray();

        var list = Read(Encode(Torrent("Set", file, File("good.zip", 20))));

        list.Files.Select(f => f.HasUsablePath).Should().Equal(false, true);
        list.Files[1].Number.Should().Be(2);
    }

    [Fact]
    public void LargePieces_ShouldBeSkippedAcrossTheBufferOfTheReader()
    {
        // "pieces" longer than a kept string and than the buffer, then keys that follow it
        var torrent = Torrent("Big", File("a.zip", 10));
        var info = (Dictionary<string, object>)torrent["info"];
        info["pieces"] = new byte[300_001];
        info["source"] = "after";
        torrent["url-list"] = new object[] { "http://localhost/" };

        Read(Encode(torrent)).Files.Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html><html></html>")]
    [InlineData("i1e")]
    [InlineData("de")]
    [InlineData("d8:announce3:abce")]
    public void OtherFile_ShouldBeSaidNotToBeATorrent(string content) =>
        ReasonOf(content).Should().Be("torrent.not_a_torrent");

    [Theory]
    [InlineData("d4:infod6:lengthi5e4:name1:a")]                          // never ended
    [InlineData("d4:infod6:length")]                                      // key without value
    [InlineData("d4:infod6:lengthi-5e4:name1:aee")]                       // negative size
    [InlineData("d4:infod6:lengthi05e4:name1:aee")]                       // leading zero
    [InlineData("d4:infod6:lengthi-0e4:name1:aee")]
    [InlineData("d4:infod6:lengthie4:name1:aee")]                         // no digit
    [InlineData("d4:infod6:lengthi5x4:name1:aee")]
    [InlineData("d4:infod6:lengthi9223372036854775808e4:name1:aee")]      // beyond a long
    [InlineData("d4:infod6:lengthi99999999999999999999e4:name1:aee")]
    [InlineData("d4:infod6:lengthi5e4:name0:ee")]                         // no name
    [InlineData("d4:infod6:lengthi5eee")]
    [InlineData("d4:infod4:name1:aee")]                                   // neither files nor length
    [InlineData("d4:infod5:filesle4:name1:aee")]                          // no file
    [InlineData("d4:infod5:filesi1e4:name1:aee")]                         // another type
    [InlineData("d4:infod5:filesld6:lengthi1eee4:name1:aee")]             // file without path
    [InlineData("d4:infod5:filesld4:pathl1:aeee4:name1:aee")]             // file without size
    [InlineData("d4:infod5:filesld6:lengthi1e4:patheee4:name1:aee")]
    [InlineData("d4:infod5:filesld6:lengthi1e4:pathleee4:name1:aee")]     // empty path
    [InlineData("d4:infod6:lengthi5e4:name1:ae4:infod6:lengthi6e4:name1:bee")] // two contents
    [InlineData("d4:info4:abcde")]
    [InlineData("di1e4:infoe")]                                           // key that is not a string
    [InlineData("d4:infod6:lengthi5e4:name99999999999:aee")]              // lengths beyond the file
    [InlineData("d4:infod6:lengthi5e4:name2147483648:aee")]
    [InlineData("d8:announce500:abc4:infod6:lengthi5e4:name1:aee")]
    [InlineData("d4:infoe")]
    public void DamagedTorrent_ShouldBeRefused(string content) =>
        ReasonOf(content).Should().Be("torrent.damaged");

    [Fact]
    public void SizesBeyondALong_ShouldBeRefused() =>
        ReasonOf(Encode(Torrent("Set", File("a", long.MaxValue), File("b", 1)))).Should().Be("torrent.damaged");

    [Fact]
    public void LargestInteger_ShouldBeRead() =>
        Read(Encode(Torrent("Set", File("a", long.MaxValue)))).TotalSize.Should().Be(long.MaxValue);

    [Fact]
    public void Nesting_ShouldBeLimitedEvenInASkippedValue()
    {
        static byte[] Nested(int levels) => Encoding.ASCII.GetBytes(
            "d1:a" + new string('l', levels) + new string('e', levels) + "4:infod6:lengthi5e4:name1:aee");

        Read(Nested(TorrentReader.MaxDepth - 1)).Files.Should().ContainSingle();
        ReasonOf(Nested(TorrentReader.MaxDepth)).Should().Be("torrent.damaged");
        ReasonOf(Encoding.ASCII.GetBytes("d1:a" + new string('l', 5_000_000))).Should().Be("torrent.damaged");
    }

    [Fact]
    public void KeptStringsAndPaths_ShouldBeLimited()
    {
        ReasonOf(Encode(Torrent("Set", File(new string('a', TorrentReader.MaxStringLength + 1), 1)))).Should().Be("torrent.damaged");
        ReasonOf(Encode(Torrent("Set", File(string.Join('/', Enumerable.Repeat("a", TorrentReader.MaxPathSegments + 1)), 1)))).Should().Be("torrent.damaged");
    }

    [Fact]
    public void TooManyFiles_ShouldBeRefused()
    {
        var reader = new TorrentReader { FileLimit = 2 };

        Read(Encode(Torrent("Set", File("a", 1), File("b", 1))), reader).Files.Should().HaveCount(2);
        ReasonOf(Encode(Torrent("Set", File("a", 1), File("b", 1), File("c", 1))), reader).Should().Be("torrent.too_many_files");
    }

    [Fact]
    public void TooLargeFile_ShouldBeRefusedBeforeItIsRead()
    {
        var path = _tmp.GetFilePath("huge.torrent");
        using (var stream = System.IO.File.Create(path))
        {
            stream.SetLength((TorrentReader.MaxSizeMegabytes * 1024L * 1024) + 1);
        }

        FluentActions.Invoking(() => new TorrentReader().Read(path)).Should().Throw<TorrentReadException>()
            .Which.Reason.Key.Should().Be("torrent.too_large");
    }

    [Fact]
    public void FileThatCannotBeOpened_ShouldGiveItsReason()
    {
        foreach (var path in new[] { _tmp.GetFilePath("missing.torrent"), _tmp.Path, string.Empty })
        {
            FluentActions.Invoking(() => new TorrentReader().Read(path)).Should().Throw<TorrentReadException>()
                .Which.Reason.Key.Should().Be("torrent.unreadable");
        }
    }

    [Fact]
    public void Cancellation_ShouldStopTheReading()
    {
        using var stream = new MemoryStream(Encode(Torrent("Set", File("a", 1))));

        FluentActions.Invoking(() => new TorrentReader().Read(stream, new CancellationToken(canceled: true)))
            .Should().Throw<OperationCanceledException>();
    }

    private static readonly Gen<(string Path, long Size, bool Padding)[]> Files = Gen.Select(
        Gen.String[Gen.Char["abc é(),-.日1"], 1, 12].Array[1, 4].Select(segments => string.Join('/', segments)),
        Gen.Long[0, 1L << 40],
        Gen.Bool).Array[1, 40];

    [Fact]
    public void EncodedTorrent_ShouldGiveBackItsFiles() => Files.Sample(files =>
    {
        var torrent = Torrent("Set", [.. files.Select(f => File(f.Path, f.Size, f.Padding ? "p" : null))]);
        var list = Read(Encode(torrent));

        return list.Files.Select(f => (f.FullPath, f.Size, f.IsPadding)).SequenceEqual(files)
            && list.Files.Select(f => f.Number).SequenceEqual(Enumerable.Range(1, files.Length))
            && list.TotalSize == files.Where(f => !f.Padding).Sum(f => f.Size)
            && list.InfoHashV1 == Convert.ToHexStringLower(SHA1.HashData(Encode(torrent["info"])));
    });

    [Fact]
    public void TorrentCutShort_ShouldAlwaysBeRefused() => Files.Select(Gen.Double.Unit).Sample((files, at) =>
    {
        var torrent = Encode(Torrent("Set", [.. files.Select(f => File(f.Path, f.Size))]));

        return IsRefused(torrent[..(int)(at * torrent.Length)]);
    });

    [Fact]
    public void AlteredTorrent_ShouldBeReadOrRefusedAndNothingElse() =>
        Files.Select(Gen.Select(Gen.UInt, Gen.Byte).Array[1, 8]).Sample((files, changes) =>
        {
            var torrent = Encode(Torrent("Set", [.. files.Select(f => File(f.Path, f.Size))]));
            foreach (var (at, value) in changes)
            {
                torrent[at % torrent.Length] = value;
            }

            // Any exception but a TorrentReadException fails the property
            IsRefused(torrent);
        });

    private static bool IsRefused(byte[] torrent)
    {
        try
        {
            Read(torrent);
            return false;
        }
        catch (TorrentReadException)
        {
            return true;
        }
    }
}
