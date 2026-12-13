using Jellyfin.Plugin.Hardcover.Hardcover;
using Xunit;

namespace Jellyfin.Plugin.Hardcover.Tests;

public sealed class BookTitleMatcherTests
{
    [Theory]
    [InlineData("The Hitchhiker's Guide", "the hitchhikers guide")]
    [InlineData("Dune: Messiah!", "dune messiah")]
    [InlineData("  Project   Hail Mary  ", "project hail mary")]
    [InlineData("", "")]
    public void Normalize_CleansPunctuationAndCase(string input, string expected)
    {
        Assert.Equal(expected, BookTitleMatcher.Normalize(input));
    }

    [Theory]
    [InlineData("978-0-441-17271-9", "9780441172719")]
    [InlineData("0-441-17271-7", "0441172717")]
    [InlineData("043942089x", "043942089X")]
    [InlineData("not-an-isbn", null)]
    public void NormalizeIsbn_ValidatesAndStripsFormatting(string input, string? expected)
    {
        Assert.Equal(expected, BookTitleMatcher.NormalizeIsbn(input));
    }

    [Fact]
    public void SelectBestMatch_PrefersExactIsbnMatch()
    {
        var hits = new List<HardcoverSearchHit>
        {
            new() { Id = 1, Title = "Dune", Authors = ["Frank Herbert"], Isbns = ["9780000000001"] },
            new() { Id = 2, Title = "Dune (Special Edition)", Authors = ["Frank Herbert"], Isbns = ["9780441172719"] },
        };

        var best = BookTitleMatcher.SelectBestMatch(hits, "Dune", "Frank Herbert", 1965, "978-0-441-17271-9");

        Assert.NotNull(best);
        Assert.Equal(2, best.Id);
    }

    [Fact]
    public void SelectBestMatch_MatchesAuthorSurnameAndRejectsWrongAuthor()
    {
        var hits = new List<HardcoverSearchHit>
        {
            new() { Id = 10, Title = "Foundation", Authors = ["Someone Else"], ReleaseYear = 2020 },
            new() { Id = 20, Title = "Foundation", Authors = ["Isaac Asimov"], ReleaseYear = 1951 },
        };

        var best = BookTitleMatcher.SelectBestMatch(hits, "Foundation", "Asimov", 1951);

        Assert.NotNull(best);
        Assert.Equal(20, best.Id);
    }

    [Fact]
    public void SelectBestMatch_ReturnsNullWhenNoTitleMatches()
    {
        var hits = new List<HardcoverSearchHit>
        {
            new() { Id = 99, Title = "Completely Different Book", Authors = ["Jane Doe"] },
        };

        var best = BookTitleMatcher.SelectBestMatch(hits, "Dune", "Frank Herbert");

        Assert.Null(best);
    }

    [Theory]
    [InlineData("/media/audiobooks/Brandon Sanderson/Mistborn/The Final Empire.m4b", "Brandon Sanderson")]
    [InlineData("/library/books/Frank Herbert/Dune.epub", "Frank Herbert")]
    [InlineData("/other/random/file.epub", null)]
    public void InferAuthorFromPath_ExtractsAuthorFolder(string path, string? expected)
    {
        Assert.Equal(expected, BookTitleMatcher.InferAuthorFromPath(path));
    }
}
