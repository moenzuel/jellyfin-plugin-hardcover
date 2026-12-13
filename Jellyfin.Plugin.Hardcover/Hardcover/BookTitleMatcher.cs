using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// Normalizes book titles, author names, and ISBNs and picks the best matching Hardcover search hit.
/// </summary>
public static partial class BookTitleMatcher
{
    /// <summary>
    /// Normalizes text to lowercase alphanumeric tokens separated by single spaces.
    /// </summary>
    /// <param name="text">Input text.</param>
    /// <returns>Normalized string.</returns>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = text
            .ToLowerInvariant()
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("\u2019", string.Empty, StringComparison.Ordinal);

        return SpacesRegex().Replace(NonWordRegex().Replace(cleaned, " "), " ").Trim();
    }

    /// <summary>
    /// Normalizes an ISBN-10 or ISBN-13 string by stripping hyphens and spaces.
    /// </summary>
    /// <param name="rawIsbn">Raw ISBN input.</param>
    /// <returns>Clean 10- or 13-character ISBN, or <see langword="null"/> if invalid.</returns>
    public static string? NormalizeIsbn(string? rawIsbn)
    {
        if (string.IsNullOrWhiteSpace(rawIsbn))
        {
            return null;
        }

        var cleaned = rawIsbn
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToUpperInvariant();

        if (cleaned.Length == 13 && cleaned.All(char.IsAsciiDigit))
        {
            return cleaned;
        }

        if (cleaned.Length == 10
            && cleaned[..9].All(char.IsAsciiDigit)
            && (char.IsAsciiDigit(cleaned[9]) || cleaned[9] == 'X'))
        {
            return cleaned;
        }

        return null;
    }

    /// <summary>
    /// Picks the highest-scoring Hardcover search hit for a given title, optional author, optional year, and optional ISBN.
    /// </summary>
    /// <param name="hits">Candidate hits from Hardcover search.</param>
    /// <param name="title">Desired book title.</param>
    /// <param name="author">Optional author name.</param>
    /// <param name="year">Optional publication year.</param>
    /// <param name="isbn">Optional ISBN-10 or ISBN-13.</param>
    /// <returns>Best matching hit, or <see langword="null"/> if none meet the threshold.</returns>
    public static HardcoverSearchHit? SelectBestMatch(
        IReadOnlyList<HardcoverSearchHit> hits,
        string? title,
        string? author = null,
        int? year = null,
        string? isbn = null)
    {
        if (hits.Count == 0)
        {
            return null;
        }

        var normalizedIsbn = NormalizeIsbn(isbn);
        if (normalizedIsbn is not null)
        {
            var isbnMatch = hits.FirstOrDefault(h =>
                h.Isbns.Any(candidate => string.Equals(NormalizeIsbn(candidate), normalizedIsbn, StringComparison.Ordinal)));
            if (isbnMatch is not null)
            {
                return isbnMatch;
            }
        }

        var wantedTitle = Normalize(title);
        if (string.IsNullOrEmpty(wantedTitle))
        {
            return null;
        }

        var wantedAuthor = Normalize(author);
        var wantedSurname = wantedAuthor.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

        HardcoverSearchHit? bestHit = null;
        var bestScore = 0;

        foreach (var hit in hits)
        {
            var score = ScoreHit(hit, wantedTitle, wantedAuthor, wantedSurname, year);
            if (score > bestScore)
            {
                bestScore = score;
                bestHit = hit;
            }
        }

        // Require at least a title match (exact or prefix/subtitle match).
        return bestScore >= 50 ? bestHit : null;
    }

    private static int ScoreHit(
        HardcoverSearchHit hit,
        string wantedTitle,
        string wantedAuthor,
        string? wantedSurname,
        int? year)
    {
        var hitTitle = Normalize(hit.Title);
        if (string.IsNullOrEmpty(hitTitle))
        {
            return 0;
        }

        var score = 0;
        if (string.Equals(hitTitle, wantedTitle, StringComparison.Ordinal))
        {
            score += 100;
        }
        else if (hitTitle.StartsWith(wantedTitle + " ", StringComparison.Ordinal)
                 || wantedTitle.StartsWith(hitTitle + " ", StringComparison.Ordinal))
        {
            // Subtitle variations like "Dune: Book One" vs "Dune"
            score += 70;
        }
        else
        {
            return 0;
        }

        if (!string.IsNullOrEmpty(wantedAuthor))
        {
            var normalizedAuthors = hit.Authors.Select(Normalize).Where(a => a.Length > 0).ToList();
            if (normalizedAuthors.Any(a => string.Equals(a, wantedAuthor, StringComparison.Ordinal)))
            {
                score += 50;
            }
            else if (wantedSurname is not null && normalizedAuthors.Any(a => a.Contains(wantedSurname, StringComparison.Ordinal)))
            {
                score += 30;
            }
            else if (normalizedAuthors.Count > 0)
            {
                // Author was explicitly supplied and completely disagreed with the hit.
                score -= 60;
            }
        }

        if (year.HasValue && hit.ReleaseYear.HasValue)
        {
            var diff = Math.Abs(year.Value - hit.ReleaseYear.Value);
            if (diff == 0)
            {
                score += 15;
            }
            else if (diff <= 2)
            {
                score += 5;
            }
        }

        return score;
    }

    /// <summary>
    /// Attempts to infer an author name from common library folder conventions such as
    /// <c>/books/Author/Book/file.epub</c> or <c>/audiobooks/Author/Series/Book/file.m4b</c>.
    /// </summary>
    /// <param name="path">Media file path.</param>
    /// <returns>Inferred author folder name, or <see langword="null"/> if not determinable.</returns>
    public static string? InferAuthorFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var rootIdx = Array.FindIndex(
            parts,
            p => p.Equals("audiobooks", StringComparison.OrdinalIgnoreCase)
                 || p.Equals("books", StringComparison.OrdinalIgnoreCase)
                 || p.Equals("ebooks", StringComparison.OrdinalIgnoreCase)
                 || p.Equals("comics", StringComparison.OrdinalIgnoreCase));

        return rootIdx >= 0 && rootIdx + 1 < parts.Length - 1 ? parts[rootIdx + 1] : null;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NonWordRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();
}
