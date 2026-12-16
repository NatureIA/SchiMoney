using Atlas.Data;
using Atlas.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using SchiMoney.Web.Models;
namespace SchiMoney.Web.Controllers;
[Authorize]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MigrationController(FinanceDbContext db,CurrentUser current,UserManager<ApplicationUser> users,ILogger<MigrationController> logger):Controller {
 [HttpPost,ValidateAntiForgeryToken,RequestSizeLimit(FinanceTransfer.MaxBytes+65536)]
 [RequestFormLimits(MultipartBodyLengthLimit=FinanceTransfer.MaxBytes+65536)]
 public async Task<IActionResult> Import(IFormFile? file,bool confirm,CancellationToken ct){
  IActionResult Fail(string msg){TempData["Error"]=msg;return RedirectToAction("Index","Account");}
  var account=await users.GetUserAsync(User);
  if(account is null||account.BusinessEnabled)return Forbid();
  if(!Request.IsHttps)return StatusCode(403,"A importação financeira requer uma conexão HTTPS segura.");
  if(!confirm)return Fail("Confirme que deseja importar para sua conta online.");
  if(file==null||file.Length<=40||file.Length>FinanceTransfer.MaxBytes)return Fail("Selecione um arquivo de migração .atlasmig válido (até 32 MB).");
  // Validate the password-free file before writing. All ownership comes from the authenticated account.
  try{
   using var ms=new MemoryStream();await file.CopyToAsync(ms,ct);
   if(ms.Length>FinanceTransfer.MaxBytes)return Fail("Arquivo acima do limite de 32 MB.");
   var data=FinanceTransfer.Deserialize(ms.ToArray());
   var expenses=data.Expenses.Count;var revenues=data.Revenues.Count;
   await FinanceTransferImport.ApplyAsync(data,db,current.Id,ct);
   TempData["Success"]=$"Migração concluída: {expenses} despesas e {revenues} receitas importadas. Seus dados locais permanecem intactos.";
   return RedirectToAction("Index","Account");
  }catch(InvalidDataException){return Fail("Arquivo inválido ou de versão anterior. Exporte novamente pelo ATLAS Offline atualizado.");}
  catch(JsonException){return Fail("Arquivo de migração inválido ou incompatível.");}
  catch(InvalidOperationException){return Fail("A importação exige uma conta ativa sem movimentações financeiras e só pode ser realizada uma vez.");}
  catch(OperationCanceledException){throw;}
  catch(Exception e){logger.LogWarning("Falha de importação financeira: {Type}",e.GetType().Name);return Fail("Não foi possível importar. Confira seus lançamentos antes de tentar novamente.");}
 }
}
