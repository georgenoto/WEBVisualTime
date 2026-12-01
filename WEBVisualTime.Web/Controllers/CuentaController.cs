using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WEBVisualTime.Servicios.Autenticacion;
using WEBVisualTime.Web.Infrastructure;

namespace WEBVisualTime.Web.Controllers;

[Route("Cuenta")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class CuentaController(IFrontOfficeAuthentication frontOffice) : Controller
{
    [AllowAnonymous]
    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl)
        => User.Identity?.IsAuthenticated == true
            ? GoToDestination(returnUrl)
            : View(new LoginInput { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null });

    [AllowAnonymous]
    [HttpPost("Login")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("login")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Login(LoginInput input, CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated == true)
            return GoToDestination(input.ReturnUrl);

        if (!ModelState.IsValid)
            return View(input);

        try
        {
            var account = await frontOffice.ValidateAsync(input.Email.Trim(), input.Password, cancellationToken);
            if (account is not null)
            {
                var properties = new AuthenticationProperties();
                VisualTimeAccess.StartSession(properties, TimeProvider.System.GetUtcNow());
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                    VisualTimeAccess.CreatePrincipal(account), properties);
                return GoToDestination(input.ReturnUrl);
            }

            ModelState.AddModelError(string.Empty, "No se pudo iniciar sesión con el correo y la contraseña ingresados.");
        }
        catch (FrontOfficeUnavailableException)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ModelState.AddModelError(string.Empty, "El servicio de inicio de sesión está temporalmente indisponible.");
        }

        return View(input);
    }

    [HttpPost("Salir")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Salir()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    private IActionResult GoToDestination(string? returnUrl)
        => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
}

public sealed class LoginInput
{
    [Required(ErrorMessage = "Ingrese su correo electrónico.")]
    [EmailAddress(ErrorMessage = "Ingrese un correo electrónico válido.")]
    [StringLength(255, ErrorMessage = "El correo supera la longitud permitida.")]
    public string Email { get; set; } = "";

    [Required(AllowEmptyStrings = true, ErrorMessage = "Ingrese su contraseña.")]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    [StringLength(1024, MinimumLength = 1, ErrorMessage = "Ingrese una contraseña válida.")]
    public string Password { get; set; } = "";

    public string? ReturnUrl { get; set; }
}
