using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Hardcover.Hardcover;
using Jellyfin.Plugin.Hardcover.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Hardcover.Tests;

public sealed class HardcoverMetadataProviderTests
{
    [Fact]
    public void ToBookMetadataResult_MapsCoreFieldsSeriesGenresAndProviderIds()
    {
        var hcBook = new HardcoverBook
        {
            Id = 555,
            Title = "Project Hail Mary",
            Slug = "project-hail-mary",
            Description = "Ryland Grace wakes up alone on a spaceship.",
            ReleaseDate = new DateTime(2021, 5, 4, 0, 0, 0, DateTimeKind.Utc),
            ReleaseYear = 2021,
            Rating = 4.6f,
            Genres = ["Science Fiction"],
            Tags = ["Space", "Hopeful"],
            Contributors =
            [
                new HardcoverContributor("Andy Weir", "Author"),
            ],
            Series =
            [
                new HardcoverSeriesInfo("Standalone Series", 2.5f),
            ],
            Editions =
            [
                new HardcoverEdition(1, "9780593135204", "0593135202", null, 58000, 496, null),
            ],
        };

        var result = HardcoverMetadataMapper.ToBookMetadataResult(hcBook);

        Assert.True(result.HasMetadata);
        Assert.Equal("Project Hail Mary", result.Item.Name);
        Assert.Equal(2021, result.Item.ProductionYear);
        Assert.Equal(9.2f, result.Item.CommunityRating);
        Assert.Equal("Standalone Series", result.Item.SeriesName);
        Assert.Equal(2, result.Item.IndexNumber);
        Assert.Equal("555", result.Item.GetProviderId(HardcoverExternalId.ProviderKey));
        Assert.Equal("project-hail-mary", result.Item.GetProviderId(HardcoverExternalId.SlugProviderKey));
        Assert.Equal("9780593135204", result.Item.GetProviderId("Isbn"));
        Assert.Single(result.People, p => p.Name == "Andy Weir" && p.Type == PersonKind.Author);
    }

    [Fact]
    public void ToAudioBookMetadataResult_PopulatesArtistsAndAlbum()
    {
        var hcBook = new HardcoverBook
        {
            Id = 777,
            Title = "Dune",
            Slug = "dune",
            Contributors =
            [
                new HardcoverContributor("Frank Herbert", "Author"),
                new HardcoverContributor("Scott Brick", "Narrator"),
            ],
        };

        var result = HardcoverMetadataMapper.ToAudioBookMetadataResult(hcBook);

        Assert.True(result.HasMetadata);
        Assert.Equal("Dune", result.Item.Album);
        Assert.Equal(["Frank Herbert"], result.Item.Artists);
        Assert.Equal(["Frank Herbert"], result.Item.AlbumArtists);
        Assert.Equal("777", result.Item.GetProviderId(HardcoverExternalId.ProviderKey));
    }

    [Fact]
    public void ExternalUrlProvider_PrefersSlugOverNumericId()
    {
        var provider = new HardcoverExternalUrlProvider();
        var book = new Book();
        book.SetProviderId(HardcoverExternalId.ProviderKey, "101");
        book.SetProviderId(HardcoverExternalId.SlugProviderKey, "dune");

        var urls = provider.GetExternalUrls(book).ToList();

        Assert.Equal(["https://hardcover.app/books/dune"], urls);
    }

    [Fact]
    public void ToPersonMetadataResult_MapsAuthorFieldsAndExternalUrlUsesAuthorsPath()
    {
        var author = new HardcoverAuthor
        {
            Id = 77,
            Name = "Mark Arrows",
            Slug = "mark-arrows",
            Bio = "Author of 12 Miles Below.",
            BornDate = new DateTime(1990, 4, 12, 0, 0, 0, DateTimeKind.Utc),
            BornYear = 1990,
            Location = "Canada",
            ImageUrl = "https://cdn.example/mark.jpg",
        };

        var result = HardcoverMetadataMapper.ToPersonMetadataResult(author);

        Assert.True(result.HasMetadata);
        Assert.Equal("Mark Arrows", result.Item.Name);
        Assert.Equal("Author of 12 Miles Below.", result.Item.Overview);
        Assert.Equal(1990, result.Item.ProductionYear);
        Assert.Equal(["Canada"], result.Item.ProductionLocations);
        Assert.Equal("77", result.Item.GetProviderId(HardcoverExternalId.ProviderKey));
        Assert.Equal("mark-arrows", result.Item.GetProviderId(HardcoverExternalId.SlugProviderKey));

        var externalId = new HardcoverPersonExternalId();
        Assert.True(externalId.Supports(result.Item));
        Assert.Equal(MediaBrowser.Model.Providers.ExternalIdMediaType.Person, externalId.Type);

        var urlProvider = new HardcoverExternalUrlProvider();
        Assert.Equal(["https://hardcover.app/authors/mark-arrows"], urlProvider.GetExternalUrls(result.Item).ToList());
    }
}
