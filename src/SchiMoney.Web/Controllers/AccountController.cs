using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SchiMoney.Web.Models;
using Atlas.Data;
using Atlas.Services;
using Atlas.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace SchiMoney.Web.Controllers;

[Route("conta")]
public class AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, FinanceDbContext db, CurrentUser current, AuditService audit, ILogger<AccountController> logger) : Controller
{
    [AllowAnonymous, HttpGet("entrar")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    [AllowAnonymous, HttpPost("entrar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await userManager.FindByEmailAsync(model.Email.Trim());
        var result = user is null ? Microsoft.AspNetCore.Identity.SignInResult.Failed : await signInManager.PasswordSignInAsync(
            user, model.Password, model.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
            return LocalRedirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);

        ModelState.AddModelError(string.Empty, "E-mail ou senha inválidos.");
        return View(model);
    }

    [Authorize, HttpPost("sair"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [Authorize, HttpGet("perfil"), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(CancellationToken ct) {
        var user=await userManager.GetUserAsync(User);
        if(user is null)return Forbid();
        var hasPhoto=await db.ProfilePhotos.AnyAsync(x=>x.UserId==current.Id,ct);
        return View(new AccountProfileVm(current.Name,user.Email??"",user.CreatedAtUtc,hasPhoto));
    }

    [Authorize, HttpPost("nome"),ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateName(string? displayName,CancellationToken ct) {
        var name=displayName?.Trim();
        if(string.IsNullOrWhiteSpace(name)||name.Length<2||name.Length>120||name.Contains('@')||name.Any(char.IsControl)) {
            TempData["Error"]="Informe um nome válido de 2 a 120 caracteres, sem utilizar o e-mail.";
            return RedirectToAction(nameof(Index));
        }
        var user=await userManager.GetUserAsync(User);
        if(user is null)return Forbid();
        user.DisplayName=name;
        var result=await userManager.UpdateAsync(user);
        if(!result.Succeeded){TempData["Error"]="Não foi possível atualizar o nome.";return RedirectToAction(nameof(Index));}
        await signInManager.RefreshSignInAsync(user);
        TempData["Success"]="Nome atualizado com sucesso.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize, HttpGet("foto"), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> Photo(CancellationToken ct) {
        Response.Headers["X-Content-Type-Options"]="nosniff";
        var image=await db.ProfilePhotos.AsNoTracking()
            .Where(x=>x.UserId==current.Id)
            .Select(x=>x.Image).SingleOrDefaultAsync(ct);
        return image is null?NoContent():File(image,"image/webp");
    }

    [Authorize, HttpPost("foto"),ValidateAntiForgeryToken,RequestSizeLimit(196608)]
    [RequestFormLimits(MultipartBodyLengthLimit=196608)]
    public async Task<IActionResult> UploadPhoto(IFormFile? photo,CancellationToken ct) {
        if(await userManager.GetUserAsync(User) is null)return Forbid();
        if(photo is null||photo.Length<=0||photo.Length>ProfilePhotoService.MaxUploadBytes)
            return BadRequest(new{error="Selecione uma foto válida e tente novamente."});
        byte[]? image;
        try {
            using var input=new MemoryStream();
            await photo.CopyToAsync(input,ct);
            image=ProfilePhotoService.Normalize(input.ToArray());
        }catch(OperationCanceledException){throw;}
        catch(Exception e) {
            logger.LogWarning(e,"Não foi possível processar uma foto de perfil.");
            return BadRequest(new{error="Não foi possível processar a foto. Tente outra imagem."});
        }
        if(image is null)return BadRequest(new{error="Imagem inválida ou acima do limite de armazenamento. Tente outra foto."});
        // A unique key plus range lock keeps concurrent uploads to one image per user.
        var userId=current.Id;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            IF EXISTS (SELECT 1 FROM dbo.AtlasProfilePhotos WITH (UPDLOCK,HOLDLOCK) WHERE UserId={userId})
                UPDATE dbo.AtlasProfilePhotos SET Image={image},UpdatedAtUtc=SYSUTCDATETIME() WHERE UserId={userId};
            ELSE
                INSERT INTO dbo.AtlasProfilePhotos(UserId,Image,UpdatedAtUtc) VALUES({userId},{image},SYSUTCDATETIME());
            """,ct);
        audit.Add("UPDATE","ProfilePhoto",userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        TempData["Success"]="Foto de perfil atualizada com sucesso.";
        return Json(new{success=true});
    }

    [Authorize, HttpPost("foto/remover"),ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePhoto(CancellationToken ct) {
        if(await userManager.GetUserAsync(User) is null)return Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var removed=await db.ProfilePhotos.Where(x=>x.UserId==current.Id).ExecuteDeleteAsync(ct);
        if(removed>0) {
            audit.Add("DELETE","ProfilePhoto",current.Id);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        TempData["Success"]="Foto de perfil removida.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize, HttpGet("seguranca")]
    public IActionResult Security()=>View();

    [Authorize, HttpPost("seguranca"),ValidateAntiForgeryToken,RequestSizeLimit(16384)]
    public async Task<IActionResult> ChangePassword(string? currentPassword,string? newPassword,string? confirmPassword,CancellationToken ct) {
        IActionResult Fail(string message) {
            TempData["Error"]=message;
            return RedirectToAction(nameof(Security));
        }
        if(string.IsNullOrEmpty(currentPassword)||currentPassword.Length>512)
            return Fail("Informe sua senha atual.");
        if(string.IsNullOrEmpty(newPassword)||newPassword.Length<12||newPassword.Length>128)
            return Fail("A nova senha deve ter entre 12 e 128 caracteres.");
        if(newPassword!=confirmPassword)return Fail("A confirmação não corresponde à nova senha.");
        if(currentPassword==newPassword)return Fail("Escolha uma senha diferente da atual.");
        var user=await userManager.GetUserAsync(User);
        if(user is null)return Forbid();
        var result=await userManager.ChangePasswordAsync(user,currentPassword,newPassword);
        if(!result.Succeeded)return Fail(string.Join(" ",result.Errors.Select(e=>e.Description)));
        await signInManager.RefreshSignInAsync(user);
        audit.Add("UPDATE","AccountPassword",current.Id);
        await db.SaveChangesAsync(ct);
        TempData["Success"]="Senha alterada com sucesso.";
        return RedirectToAction(nameof(Security));
    }
}
