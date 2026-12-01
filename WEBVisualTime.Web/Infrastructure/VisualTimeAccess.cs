using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using WEBVisualTime.Servicios.Autenticacion;

namespace WEBVisualTime.Web.Infrastructure;

public static class VisualTimeAccess
{
    private const string OracleUserCodeClaim = "visualtime:oracle-user-code";
    private const string CheckedAtKey = "visualtime:checked-at";
    private const string SessionEndKey = "visualtime:session-end";
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(5);

    public static ClaimsPrincipal CreatePrincipal(FrontOfficeAccount account)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.UserId.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, account.DisplayName)
        };
        if (account.OracleUserCode is int code)
            claims.Add(new Claim(OracleUserCodeClaim, code.ToString(CultureInfo.InvariantCulture)));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public static int? OracleUserCode(ClaimsPrincipal? principal)
        => int.TryParse(principal?.FindFirstValue(OracleUserCodeClaim), NumberStyles.None,
            CultureInfo.InvariantCulture, out var code) && code > 0 ? code : null;

    public static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var now = context.Options.TimeProvider?.GetUtcNow() ?? DateTimeOffset.UtcNow;
        if (!long.TryParse(context.Properties.GetString(SessionEndKey), NumberStyles.None,
                CultureInfo.InvariantCulture, out var sessionEnd) || sessionEnd <= now.ToUnixTimeSeconds())
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        if (context.Properties.GetString(CheckedAtKey) is { } value &&
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var lastCheck) &&
            lastCheck <= now.ToUnixTimeSeconds() &&
            now.ToUnixTimeSeconds() - lastCheck < RecheckInterval.TotalSeconds)
            return;

        if (int.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
            CultureInfo.InvariantCulture, out var userId) && userId > 0)
        {
            try
            {
                var auth = context.HttpContext.RequestServices.GetRequiredService<IFrontOfficeAuthentication>();
                var account = await auth.GetActiveAccountAsync(userId, context.HttpContext.RequestAborted);
                if (account?.UserId == userId)
                {
                    context.ReplacePrincipal(CreatePrincipal(account));
                    SetLastCheck(context.Properties, now);
                    context.ShouldRenew = true;
                    return;
                }
            }
            catch (FrontOfficeUnavailableException)
            {
                context.RejectPrincipal();
                return;
            }
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    public static void StartSession(AuthenticationProperties properties, DateTimeOffset now)
    {
        properties.IssuedUtc = now;
        properties.ExpiresUtc = now + SessionLifetime;
        properties.SetString(SessionEndKey, properties.ExpiresUtc.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        SetLastCheck(properties, now);
    }

    private static void SetLastCheck(AuthenticationProperties properties, DateTimeOffset now)
        => properties.SetString(CheckedAtKey, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
}
