using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// In the container, the built React app sits in <c>wwwroot</c> and the API serves it: one origin,
/// no CORS, and the same layout on AWS and Azure. In development, Vite serves the frontend instead
/// and <c>wwwroot</c> does not exist, so nothing here is active.
/// </summary>
internal static class FrontendHosting
{
    public static bool IsBundled(IWebHostEnvironment environment) =>
        environment.WebRootPath is { } root && File.Exists(Path.Combine(root, "index.html"));

    public static void UseBundledFrontend(this WebApplication app)
    {
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                // Vite fingerprints files in /assets (name changes with content): cache for a year.
                // Everything else (index.html) is revalidated so new releases appear immediately.
                context.Context.Response.Headers[HeaderNames.CacheControl] =
                    context.Context.Request.Path.StartsWithSegments("/assets")
                        ? "public, max-age=31536000, immutable"
                        : "no-cache";
            },
        });
    }

    public static void MapBundledFrontendFallback(this WebApplication app)
    {
        // Unknown API routes stay JSON errors (401 when signed out, else 404); never the app's HTML.
        app.Map("/api/{**rest}", () => Results.NotFound());
        // Any other path is a page of the single-page app, which shows its own sign-in page.
        app.MapFallbackToFile("index.html", new StaticFileOptions
        {
            OnPrepareResponse = context => context.Context.Response.Headers[HeaderNames.CacheControl] = "no-cache",
        }).AllowAnonymous();
    }
}
