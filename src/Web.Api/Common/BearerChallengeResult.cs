using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Net.Http.Headers;

namespace Web.Api.Common;

/// <summary>
/// A 401 produced by a handler (e.g. <c>Submissions.SignInRequired</c> on an anonymous endpoint) never goes through the
/// JwtBearer challenge, so it would lack the <c>WWW-Authenticate</c> header RFC 7235 §3.1 requires. This adds the same
/// <c>Bearer</c> challenge the authentication middleware sends, then writes the wrapped problem response unchanged.
/// </summary>
internal sealed class BearerChallengeResult(IResult inner) : IResult, IStatusCodeHttpResult
{
    public int? StatusCode => StatusCodes.Status401Unauthorized;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        httpContext.Response.Headers[HeaderNames.WWWAuthenticate] = JwtBearerDefaults.AuthenticationScheme;
        return inner.ExecuteAsync(httpContext);
    }
}
