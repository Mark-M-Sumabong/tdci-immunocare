namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Browser security headers on every response. The CSP allows only this site's own scripts, styles,
/// images and API calls; the frontend loads nothing from other domains. Sign-in (Module 10) runs on the
/// same domain, so it needs nothing extra. If an external sign-in provider (Entra ID, Cognito) or a CDN is
/// added, extend <see cref="ContentSecurityPolicy"/> here.
/// </summary>
internal static class SecurityHeaders
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; " +
        "font-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            await next(context);
        });
}
