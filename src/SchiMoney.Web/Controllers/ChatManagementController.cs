using System.ComponentModel.DataAnnotations;
using Atlas.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SchiMoney.Web.Controllers;

[Authorize]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
[ValidateAntiForgeryToken]
[RequestSizeLimit(24000)]
public sealed class ChatManagementController(ChatManagementService management,ILogger<ChatManagementController> logger):Controller {
    public sealed class SearchInput {
        [Required,StringLength(30)] public string Operation {get;set;}="";
        [Required,StringLength(250)] public string Term {get;set;}="";
        public int? Year {get;set;}
        public int? Month {get;set;}
    }
    public sealed class PreviewInput {
        [Required,StringLength(12000)] public string Token {get;set;}="";
        [StringLength(30)] public string Field {get;set;}="";
        [StringLength(1000)] public string Value {get;set;}="";
    }
    public sealed class ConfirmInput {
        [Required,StringLength(16000)] public string Token {get;set;}="";
    }
    private async Task<IActionResult> Run(Func<Task<object>> action,CancellationToken ct){
        if(!ModelState.IsValid)return BadRequest(new{error="Solicitação inválida. Nenhum dado foi alterado."});
        try{return Ok(await action());}
        catch(Exception ex)when(!ct.IsCancellationRequested){
            logger.LogError(ex,"Falha na gestão financeira pelo chat");
            return StatusCode(500,new{error="Não consegui confirmar o resultado. Confira o lançamento antes de tentar novamente."});
        }
    }
    [HttpPost] public Task<IActionResult> Search([FromBody] SearchInput input,CancellationToken ct)=>
        Run(()=>management.Search(input.Operation,input.Term,input.Year,input.Month,ct),ct);
    [HttpPost] public Task<IActionResult> Preview([FromBody] PreviewInput input,CancellationToken ct)=>
        Run(()=>management.Preview(input.Token,input.Field??"",input.Value??"",ct),ct);
    [HttpPost] public Task<IActionResult> Confirm([FromBody] ConfirmInput input,CancellationToken ct)=>
        Run(()=>management.Confirm(input.Token,ct),ct);
}
