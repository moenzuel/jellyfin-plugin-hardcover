using System.Globalization;
using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// Client-side rate-limiting and 429 retry handler for Hardcover's GraphQL API.
/// Hardcover allows 60 req/min with a burst bucket of 10 on free accounts; this paces requests
/// conservatively to avoid hitting 429 during bulk Jellyfin library scans.
/// </summary>
public sealed class HardcoverRateLimitHandler : DelegatingHandler
{
    private const int MaxRetries = 3;

    private static readonly RateLimiter SharedLimiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
    {
        TokenLimit = 8,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromMilliseconds(1150), // ~52 req/min steady state
        AutoReplenishment = true,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        QueueLimit = 100,
    });

    private readonly ILogger<HardcoverRateLimitHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverRateLimitHandler"/> class.
    /// </summary>
    /// <param name="logger">Logger instance.</param>
    public HardcoverRateLimitHandler(ILogger<HardcoverRateLimitHandler> logger)
        : base(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8,
        })
    {
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromSeconds(2);

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            using var lease = await SharedLimiter.AcquireAsync(1, cancellationToken).ConfigureAwait(false);
            if (!lease.IsAcquired)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            }

            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == MaxRetries)
            {
                return response;
            }

            var retryDelay = GetRetryDelay(response, delay);
            _logger.LogWarning(
                "Hardcover API returned 429 Too Many Requests (attempt {Attempt}/{MaxRetries}); retrying in {DelaySeconds}s",
                attempt + 1,
                MaxRetries,
                retryDelay.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture));

            response.Dispose();
            await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }

        return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, TimeSpan fallback)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
        {
            return delta > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : delta;
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            var until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
            {
                return until > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : until;
            }
        }

        return fallback;
    }
}
