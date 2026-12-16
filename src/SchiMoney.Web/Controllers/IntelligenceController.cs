using System.ComponentModel.DataAnnotations;
using Atlas.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SchiMoney.Web.Controllers;

[Authorize]
public sealed class IntelligenceController(AtlasLocalQueryService queries, ChatExpenseService expenseChat, ILogger<IntelligenceController> logger) : Controller {
    [HttpGet]
    public IActionResult Index() {
        Response.Headers.CacheControl="no-store";
        return View();
    }
    public sealed class AskInput {
        [Required, StringLength(1000,MinimumLength=2)]
        public string Question { get; set; } = "";
        public AtlasQueryState? PreviousQuery { get; set; }
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12000)]
    public async Task<IActionResult> Ask([FromBody] AskInput input, CancellationToken ct) {
        Response.Headers.CacheControl="no-store";
        if(!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Question))
            return BadRequest(new {error="Escreva uma pergunta com até 1.000 caracteres."});
        try {
            return Ok(await queries.AskAsync(input.Question,input.PreviousQuery,ct));
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            return StatusCode(504,new{error="A consulta demorou além do esperado. Tente novamente."});
        } catch(Exception ex) when (!ct.IsCancellationRequested) {
            logger.LogError(ex,"Falha na consulta financeira local");
            return StatusCode(500,new{error="Não consegui consultar os lançamentos. Nenhum dado foi modificado."});
        }
    }
    // Creation is deliberately separate from Ask: the existing macro queries are unchanged.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12000)]
    public async Task<IActionResult> PrepareExpense([FromBody] PrepareExpenseInput input, CancellationToken ct) {
        Response.Headers.CacheControl="no-store";
        if(!ModelState.IsValid || !ChatExpenseService.IsCreateIntent(input.Text))
            return BadRequest(new {error="Descreva explicitamente a despesa que deseja registrar."});
        try{
            return Ok(await expenseChat.PrepareAsync(input.Text.Trim(),ct));
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            return StatusCode(504,new {error="A preparação demorou além do esperado. Tente novamente."});
        }catch(Exception ex)when(!ct.IsCancellationRequested){
            logger.LogError(ex,"Falha ao preparar despesa pelo chat");
            return StatusCode(500,new {error="Não consegui preparar o lançamento. Nenhum dado foi alterado."});
        }
    }
    public sealed class PrepareExpenseInput {
        [Required, StringLength(1000,MinimumLength=2)]
        public string Text {get;set;}="";
    }
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(16000)]
    public async Task<IActionResult> ConfirmExpense([FromBody] ChatExpenseService.Draft input, CancellationToken ct) {
        Response.Headers.CacheControl="no-store";
        if(!ModelState.IsValid || string.IsNullOrWhiteSpace(input.IntentToken) ||
            input.IntentToken.Length>2048)
            return BadRequest(new {error="A confirmação é inválida. Solicite outra prévia."});
        try{
            return Ok(await expenseChat.ConfirmAsync(input,ct));
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            return StatusCode(504,new{error="Não foi possível confirmar a gravação. Não repita uma nova despesa sem conferir o histórico."});
        }catch(Exception ex)when(!ct.IsCancellationRequested){
            logger.LogError(ex,"Falha ao confirmar despesa pelo chat");
            return StatusCode(500,new{
                error="Não foi possível confirmar o resultado da gravação. Consulte Despesas antes de tentar novamente."
            });
        }
    }

}
