using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace WebFormular.Services
{
    public static class AuthenticationStateProviderExtensions
    {
        /// <summary>Id (dbo.Users) des angemeldeten Benutzers.</summary>
        public static async Task<Guid> GetUserIdAsync(this AuthenticationStateProvider provider)
        {
            var state = await provider.GetAuthenticationStateAsync();

            return Guid.TryParse(state.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? id
                : throw new InvalidOperationException("Es ist kein Benutzer angemeldet.");
        }
    }
}
