using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.Api.Authentication;

/// <summary>
/// At startup, creates or updates the frontend's OIDC client registration from configuration
/// (<c>Authentication:SpaClient</c>), so each environment lists its own redirect addresses.
/// Does nothing when no redirect address is configured (e.g. in automated tests).
/// </summary>
internal sealed class SpaClientRegistration(
    IServiceProvider services,
    IOptions<AuthenticationSettings> settings,
    ILogger<SpaClientRegistration> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var spa = settings.Value.SpaClient;
        if (spa.RedirectUris.Length == 0)
        {
            return;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = SpaClientSettings.ClientId,
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit,
                DisplayName = spa.DisplayName,
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.Endpoints.EndSession,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Scopes.Profile,
                    Permissions.Scopes.Email,
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange },
            };
            foreach (var uri in spa.RedirectUris)
            {
                descriptor.RedirectUris.Add(new Uri(uri, UriKind.Absolute));
            }

            foreach (var uri in spa.PostLogoutRedirectUris)
            {
                descriptor.PostLogoutRedirectUris.Add(new Uri(uri, UriKind.Absolute));
            }

            var existing = await manager.FindByClientIdAsync(SpaClientSettings.ClientId, cancellationToken);
            if (existing is null)
            {
                await manager.CreateAsync(descriptor, cancellationToken);
                logger.LogInformation("Registered OIDC client {ClientId}.", SpaClientSettings.ClientId);
            }
            else
            {
                await manager.UpdateAsync(existing, descriptor, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            // The API still starts (and /health/ready reports the database); sign-in fails until this succeeds.
            logger.LogError(exception, "Could not register OIDC client {ClientId}.", SpaClientSettings.ClientId);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
