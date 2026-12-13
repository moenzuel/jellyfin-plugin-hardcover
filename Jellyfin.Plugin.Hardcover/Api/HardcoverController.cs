using Jellyfin.Plugin.Hardcover.Hardcover;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Hardcover.Api;

/// <summary>
/// Request payload for testing a Hardcover personal API token from the plugin configuration page.
/// </summary>
/// <param name="Token">Hardcover API token to verify.</param>
public sealed record TestTokenRequest(string Token);

/// <summary>
/// Response payload for Hardcover token verification.
/// </summary>
/// <param name="Valid">Whether the token authenticated successfully.</param>
/// <param name="UserId">Hardcover numeric user ID if valid.</param>
/// <param name="Username">Hardcover username if valid.</param>
/// <param name="Message">Human-readable status message.</param>
public sealed record TestTokenResponse(bool Valid, int? UserId, string? Username, string Message);

/// <summary>
/// Administrative API endpoints for testing Hardcover configuration from the Jellyfin dashboard.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Hardcover")]
public sealed class HardcoverController : ControllerBase
{
    private readonly IHardcoverClient _client;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverController"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    public HardcoverController(IHardcoverClient client)
    {
        _client = client;
    }

    /// <summary>
    /// Verifies a Hardcover personal API token by calling Hardcover's <c>me</c> query.
    /// </summary>
    /// <param name="request">Token test request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Verification result including the authenticated Hardcover username.</returns>
    [HttpPost("TestToken")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<TestTokenResponse>> TestToken(
        [FromBody] TestTokenRequest request,
        CancellationToken cancellationToken)
    {
        var normalized = PersonalApiTokenAuthProvider.NormalizeToken(request.Token);
        if (string.IsNullOrEmpty(normalized))
        {
            return Ok(new TestTokenResponse(false, null, null, "Token is empty."));
        }

        var credentials = new HardcoverAuthCredentials(normalized, HardcoverAuthScheme.PersonalApiToken);
        var identity = await _client.GetMeAsync(credentials, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            return Ok(new TestTokenResponse(false, null, null, "Authentication failed. Check that your Hardcover API token is valid."));
        }

        return Ok(new TestTokenResponse(
            true,
            identity.Id,
            identity.Username,
            $"Connected as {identity.Username} (ID {identity.Id})."));
    }
}
