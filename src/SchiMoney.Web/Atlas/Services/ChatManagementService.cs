using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Atlas.Services;

// An independent, explicitly confirmed write flow. No changes to creation or query services.
public sealed class ChatManagementService(FinanceDbContext db, CurrentUser user, AuditService audit, IDataProtectionProvider protection) {
    private static readonly CultureInfo Pt=CultureInfo.GetCultureInfo("pt-BR");
    private readonly IDataProtector protector=protection.CreateProtector("Atlas.ChatManagement.v1");
    public static readonly string[] Operations=["expense-edit","expense-pay","expense-unpay","revenue-edit","revenue-receive","revenue-unreceive"];
    private static readonly string[] Methods=["Pix","Dinheiro","Débito","Crédito","Transferência","Boleto"];
    public sealed record Row(long Id,string Name,decimal Amount,DateTime Date,DateTime? DueDate,string Method,bool Done,
        string? Category,string? ExpenseType,string? Notes,string? ReferenceName,DateTime? ReceivedDate,
        Guid? Series,Guid? Group,int? Installment,int? InstallmentTotal);
    public sealed record Selection(string UserId,string Operation,long Id,string Snapshot,long IssuedTicks);
    public sealed record Confirmation(Selection Selection,string Field,string Value,string Nonce);
    private static string Hash(Row row)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(row))));
    private string Protect<T>(T data)=>protector.Protect(JsonSerializer.Serialize(data));
    private T? Read<T>(string token) where T:class {
        try{return JsonSerializer.Deserialize<T>(protector.Unprotect(token));}
        catch(Exception e)when(e is CryptographicException or JsonException or ArgumentException){return null;}
    }
    private bool Valid(Selection? s)=>s is not null&&s.UserId==user.Id&&Operations.Contains(s.Operation)&&s.Id>0&&
        s.IssuedTicks>=DateTime.UtcNow.AddMinutes(-15).Ticks&&s.IssuedTicks<=DateTime.UtcNow.AddMinutes(1).Ticks;
    private static bool Expense(string op)=>op.StartsWith("expense-",StringComparison.Ordinal);
    private static bool Edit(string op)=>op.EndsWith("-edit",StringComparison.Ordinal);
    private static bool Done(string op)=>op is "expense-pay" or "revenue-receive";
    private static DateTime Today()=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).Date;
    private static string DateText(DateTime? d)=>d?.ToString("dd/MM/yyyy",Pt)??"Não informado";
    private static string Currency(decimal n)=>n.ToString("C",Pt);
    private static string Status(bool expense,bool done)=>expense?(done?"Pago":"Pendente"):(done?"Recebido":"A receber");
    private static string Label(Row r,bool expense)=>r.Name+" · "+Currency(r.Amount)+" · "+DateText(r.Date)+" · "+Status(expense,r.Done)+
        (r.Installment.HasValue?" · Parcela "+r.Installment+"/"+r.InstallmentTotal:"")+
        (r.Series.HasValue?" · Mensal":"");
    // Query before projection to ensure EF translation and consistent account ownership.
    private async Task<Row?> Get(string op,long id,CancellationToken ct){
        if(Expense(op)){
            var x=await db.Expenses.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==user.Id,ct);
            return x is null?null:From(x);
        }
        var r=await db.Revenues.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==user.Id,ct);
        return r is null?null:From(r);
    }
    private static Row From(ExpenseEntry x)=>new(x.Id,x.Description,x.Amount,x.Date,x.DueDate,x.PaymentMethod,x.Paid,x.Category,x.ExpenseType,x.Notes,null,null,x.RecurringSeriesId,x.InstallmentGroupId,x.InstallmentNumber,x.InstallmentTotal);
    private static Row From(RevenueEntry x)=>new(x.Id,x.RevenueItemName,x.Amount,x.Date,x.ExpectedReceiptDate,x.PaymentMethod,x.Received,null,null,x.Notes,x.ReferenceName,x.ReceivedDate,x.RecurringSeriesId,null,null,null);
    public async Task<object> Search(string op,string term,int? year,int? month,CancellationToken ct){
        if(!Operations.Contains(op)||string.IsNullOrWhiteSpace(term)||term.Length>250||year is <2000 or >2100||month is <1 or >12)
            return new{error="Informe o nome do lançamento e, se necessário, o mês e o ano."};
        term=term.Trim();
        const string collation="Latin1_General_100_CI_AI";
        DateTime? start=year.HasValue?new DateTime(year.Value,month??1,1):null;
        DateTime? end=start.HasValue?(month.HasValue?start.Value.AddMonths(1):start.Value.AddYears(1)):null;
        List<Row> rows;
        if(Expense(op)){
            var q=db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id&&
                EF.Functions.Collate(x.Description,collation).Contains(term));
            if(start.HasValue)q=q.Where(x=>x.Date>=start.Value&&x.Date<end!.Value);
            if(month.HasValue&&!year.HasValue)q=q.Where(x=>x.Date.Month==month.Value);
            rows=(await q.OrderByDescending(x=>x.Date).ThenByDescending(x=>x.Id).Take(13).ToListAsync(ct)).Select(From).ToList();
        }else{
            var q=db.Revenues.AsNoTracking().Where(x=>x.UserId==user.Id&&
                (EF.Functions.Collate(x.RevenueItemName,collation).Contains(term)||
                 (x.ReferenceName!=null&&EF.Functions.Collate(x.ReferenceName,collation).Contains(term))));
            if(start.HasValue)q=q.Where(x=>x.Date>=start.Value&&x.Date<end!.Value);
            if(month.HasValue&&!year.HasValue)q=q.Where(x=>x.Date.Month==month.Value);
            rows=(await q.OrderByDescending(x=>x.Date).ThenByDescending(x=>x.Id).Take(13).ToListAsync(ct)).Select(From).ToList();
        }
        if(rows.Count>12)return new{error="Encontrei mais de 12 lançamentos. Informe um nome mais específico ou o mês e o ano. Nenhum lançamento foi alterado."};
        if(rows.Count==0)return new{error="Não encontrei um lançamento com esse nome no período informado. Nenhum dado foi alterado."};
        return new{candidates=rows.Select(r=>new{label=Label(r,Expense(op)),
            token=Protect(new Selection(user.Id,op,r.Id,Hash(r),DateTime.UtcNow.Ticks))}).ToList()};
    }
    public static bool TryAmount(string value,out decimal amount){
        amount=0;
        var v=Regex.Replace(value.Trim(),@"(?i)^R\$\s*|\s*reais?$","");
        if(!Regex.IsMatch(v,@"^(?:\d+|\d{1,3}(?:\.\d{3})+)(?:,\d{1,2})?$")&&!Regex.IsMatch(v,@"^\d+\.\d{1,2}$"))return false;
        if(v.Contains(',')||Regex.IsMatch(v,@"^\d{1,3}(?:\.\d{3})+$"))v=v.Replace(".","").Replace(',','.');
        return decimal.TryParse(v,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amount)&&amount>=.01m&&amount<=999999999999.99m;
    }
    private static bool TryDate(string value,out DateTime date){
        if(AtlasMacroParser.Normalize(value)=="hoje"){date=Today();return true;}
        if(AtlasMacroParser.Normalize(value)=="ontem"){date=Today().AddDays(-1);return true;}
        return DateTime.TryParseExact(value,["d/M/yyyy","dd/MM/yyyy","yyyy-MM-dd"],Pt,DateTimeStyles.None,out date)&&date.Year is >=2000 and <=2100;
    }
    private static string? Validate(Row r,string op,string field,string value,out string normalized,out string before,out string after){
        normalized=value.Trim();before="";after="";
        if(!Edit(op)){
            if(field!=""||value!="")return "Solicitação inválida.";
            if(r.Done==Done(op))return "Esse lançamento já está com a situação solicitada. Nenhum dado foi alterado.";
            before=Status(Expense(op),r.Done);after=Status(Expense(op),Done(op));
            if(op=="revenue-receive")after+=" · Recebimento em "+DateText(Today());
            return null;
        }
        if(r.Group.HasValue)return "Para alterar os dados de um parcelamento, use Gerenciar parcelamento em Despesas. Pelo Chat, você pode marcar cada parcela como paga ou pendente.";
        if(!Expense(op)&&!r.Done&&!r.DueDate.HasValue&&field!="due")return "Esta receita está a receber sem previsão. Informe primeiro a previsão de recebimento." ;
        bool expense=Expense(op);
        switch(field){
            case "amount":
                if(!TryAmount(normalized,out var amount))return "Informe um valor válido em reais, com até duas casas decimais.";
                normalized=amount.ToString(CultureInfo.InvariantCulture);before=Currency(r.Amount);after=Currency(amount);break;
            case "name":
                if(normalized.Length==0||normalized.Length>(expense?250:160)||normalized=="__new__")return "Informe um nome válido.";
                before=r.Name;after=normalized;break;
            case "category" when expense:
                if(normalized.Length is <1 or >100||normalized=="__new__")return "Informe uma categoria válida.";
                before=r.Category??"";after=normalized;break;
            case "type" when expense:
                normalized=AtlasMacroParser.Normalize(normalized) switch{"fixa"=>"Fixa","variavel"=>"Variável",_=>""};
                if(normalized=="")return "Escolha Fixa ou Variável.";
                before=r.ExpenseType??"";after=normalized;break;
            case "method":
                var methodKey=AtlasMacroParser.Normalize(normalized);
                normalized=Methods.FirstOrDefault(x=>AtlasMacroParser.Normalize(x)==methodKey)??"";
                if(normalized==""||(!expense&&normalized=="Boleto"))return "Informe uma forma de pagamento ou recebimento válida.";
                before=r.Method;after=normalized;break;
            case "date":
            case "due":
            case "receivedDate" when !expense:
                if(field=="receivedDate"&&!r.Done)return "A receita precisa estar recebida para alterar a data de recebimento.";
                if(field=="due"&&AtlasMacroParser.Normalize(normalized) is "sem vencimento" or "sem previsao" or "nenhum"){
                    if(!expense&&!r.Done)return "Informe a previsão de recebimento da receita pendente.";
                    normalized="";before=DateText(r.DueDate);after="Não informado";break;
                }
                if(!TryDate(normalized,out var date))return "Informe uma data válida no formato dia/mês/ano.";
                if(field=="date"&&r.Series.HasValue&&(date.Year!=r.Date.Year||date.Month!=r.Date.Month))
                    return "Uma ocorrência mensal só pode mudar de dia dentro do mesmo mês.";
                normalized=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                before=DateText(field=="date"?r.Date:field=="due"?r.DueDate:r.ReceivedDate);after=DateText(date);break;
            case "notes":
            case "reference" when !expense:
                if(normalized.Length>(field=="notes"?1000:160))return "O texto é muito longo.";
                before=(field=="notes"?r.Notes:r.ReferenceName)??"Não informado";
                after=normalized.Length==0?"Não informado":normalized;break;
            default:return "Escolha um campo de edição válido.";
        }
        if(before==after)return "O lançamento já possui esse valor. Nenhum dado foi alterado.";
        return null;
    }
    public async Task<object> Preview(string token,string field,string value,CancellationToken ct){
        var s=Read<Selection>(token);
        if(!Valid(s))return new{error="A seleção expirou. Localize o lançamento novamente."};
        var r=await Get(s!.Operation,s.Id,ct);
        if(r is null||Hash(r)!=s.Snapshot)return new{error="O lançamento mudou. Localize-o novamente."};
        var error=Validate(r,s.Operation,field,value,out var normalized,out var before,out var after);
        if(error!=null)return new{error};
        // Bind the actual receipt date at preview time, so confirmation cannot silently change it.
        if(s.Operation=="revenue-receive")normalized=Today().ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        return new{preview=new{label=Label(r,Expense(s.Operation)),before,after,
            scope=r.Series.HasValue?"Somente esta ocorrência mensal.":r.Group.HasValue?"Somente esta parcela.":"Somente este lançamento.",
            token=Protect(new Confirmation(s,field,normalized,Guid.NewGuid().ToString("N")))}};
    }
    public async Task<object> Confirm(string token,CancellationToken ct){
        var c=Read<Confirmation>(token);
        if(c is null||!Valid(c.Selection))return new{error="A confirmação expirou. Solicite uma nova prévia."};
        var s=c.Selection;
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(await db.Audits.AsNoTracking().AnyAsync(x=>x.UserId==user.Id&&x.Entity=="ChatManagementConfirmation"&&x.EntityId==c.Nonce,ct))
            return new{answer="Esta alteração já foi concluída. Nenhuma alteração adicional foi realizada.",updated=true};
        var row=await Get(s.Operation,s.Id,ct);
        if(row is null||Hash(row)!=s.Snapshot)return new{error="O lançamento mudou desde a prévia. Nenhum dado foi alterado. Solicite uma nova prévia."};
        var input=c.Field=="due"&&c.Value==""?"sem vencimento":c.Value;
        // Validation expects human-formatted amounts and dates; convert canonical amounts back without losing precision.
        if(c.Field=="amount"&&decimal.TryParse(input,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var parsed))
            input=parsed.ToString("0.00",Pt);
        var err=Validate(row,s.Operation,c.Field,Edit(s.Operation)?input:"",out _,out var before,out var after);
        if(err!=null)return new{error=err};
        if(Expense(s.Operation)){
            var x=await db.Expenses.FirstAsync(x=>x.Id==s.Id&&x.UserId==user.Id,ct);
            if(!Edit(s.Operation))x.Paid=Done(s.Operation);
            else switch(c.Field){
                case "amount":x.Amount=decimal.Parse(c.Value,CultureInfo.InvariantCulture);break;
                case "name":x.Description=c.Value;break;
                case "category":x.Category=c.Value;break;
                case "type":x.ExpenseType=c.Value;break;
                case "method":x.PaymentMethod=c.Value;break;
                case "date":x.Date=DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture);break;
                case "due":x.DueDate=c.Value==""?null:DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture);break;
                case "notes":x.Notes=c.Value==""?null:c.Value;break;
            }
            audit.Add(Edit(s.Operation)?"UPDATE":Done(s.Operation)?"PAY":"UNPAY","ExpenseEntry",x.Id,new{origin="CHAT",field=c.Field,before,after,scope="single",x.Date});
        }else{
            var x=await db.Revenues.FirstAsync(x=>x.Id==s.Id&&x.UserId==user.Id,ct);
            if(!Edit(s.Operation)){
                x.Received=Done(s.Operation);
                x.ReceivedDate=x.Received?DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture):null;
                after=Status(false,x.Received)+(x.Received?" · Recebimento em "+DateText(x.ReceivedDate):"");
            }else switch(c.Field){
                case "amount":x.Amount=decimal.Parse(c.Value,CultureInfo.InvariantCulture);break;
                case "name":
                    var item=await db.RevenueItems.FirstOrDefaultAsync(i=>i.UserId==user.Id&&i.Name==c.Value,ct);
                    if(item is null)db.RevenueItems.Add(new RevenueItem{UserId=user.Id,Name=c.Value,Price=0,Active=true});else item.Active=true;
                    x.RevenueItemName=c.Value;break;
                case "method":x.PaymentMethod=c.Value;break;
                case "date":x.Date=DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture);break;
                case "due":x.ExpectedReceiptDate=c.Value==""?null:DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture);break;
                case "receivedDate":x.ReceivedDate=DateTime.ParseExact(c.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture);break;
                case "notes":x.Notes=c.Value==""?null:c.Value;break;
                case "reference":x.ReferenceName=c.Value==""?null:c.Value;break;
            }
            audit.Add(Edit(s.Operation)?"UPDATE":Done(s.Operation)?"RECEIVE":"UNRECEIVE","RevenueEntry",x.Id,new{origin="CHAT",field=c.Field,before,after,scope="single",x.Date});
        }
        audit.Add("UPDATE","ChatManagementConfirmation",c.Nonce,new{origin="CHAT",s.Operation,s.Id,c.Field});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return new{answer="Pronto! "+row.Name+" — "+after+". Alteração salva somente no lançamento selecionado.",updated=true};
    }
}
