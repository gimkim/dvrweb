using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;

namespace GimDvr;

public static class RememberedSession
{
    public const string ClaimType="gimdvr.remembered";
    public static bool IsRemembered(ClaimsPrincipal user)=>user.HasClaim(ClaimType,"true");
    public static ClaimsPrincipal Principal(ClaimsPrincipal user)
    {
        var copy=user.Clone();
        if(!IsRemembered(copy))((ClaimsIdentity)copy.Identity!).AddClaim(new(ClaimType,"true"));
        return copy;
    }
    // The ticket has no practical time limit. The user stamp is still validated on every request.
    // Disable sliding renewal: extending a MaxValue expiration would overflow DateTimeOffset.
    public static AuthenticationProperties Properties()=>new(){IsPersistent=true,AllowRefresh=false,ExpiresUtc=DateTimeOffset.MaxValue};
}
