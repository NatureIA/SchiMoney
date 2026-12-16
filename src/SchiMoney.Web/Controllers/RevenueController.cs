using Atlas.Data;
using Atlas.Domain;
using Atlas.Services;
using Atlas.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SchiMoney.Web.Controllers;
[Authorize]
public class RevenueController(FinanceDbContext db,CurrentUser current,AuditService audit,RecurringService recurrence) : Controller {
    private static readonly string[] Methods=["Pix","Dinheiro","Débito","Crédito","Transferência"];
    private async Task Options(RevenueInput input){input.Items=await db.RevenueItems.AsNoTracking().Where(x=>x.UserId==current.Id).OrderByDescending(x=>x.Active).ThenBy(x=>x.Name).ToListAsync();}
    private static DateTime TodayBrasilia() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).Date;

    [HttpGet]
    public async Task<IActionResult> Index(string? search,string? paymentMethod,int? year,int? month,string? status,string? group,int page=1){
        if(year is < 2000 or > 2100 || month is < 0 or > 12 || page<1 || page>100000)return BadRequest();
        if(status is not (null or "" or "received" or "pending"))return BadRequest();
        if(group is not (null or "" or "received" or "pending" or "overdue" or "next7"))return BadRequest();
        var today=TodayBrasilia();
        var selectedYear=year??today.Year;
        var selectedMonth=month??today.Month;
        var fullYear=selectedMonth==0;
        var first=new DateTime(selectedYear,fullYear?1:selectedMonth,1);
        var next=fullYear?first.AddYears(1):first.AddMonths(1);
        await recurrence.EnsureThroughAsync(current.Id,next.AddDays(-1));
        var competence=db.Revenues.AsNoTracking().Where(x=>x.UserId==current.Id && x.Date>=first && x.Date<next);
        var pending=await competence.Select(x=>new {x.Received,x.ExpectedReceiptDate,x.Amount}).ToListAsync();
        var seven=today.AddDays(7);
        var buckets=new List<ReceiptBucketVm>();
        void AddBucket(string key,string label,Func<bool,DateTime?,bool> match){
            var matched=pending.Where(x=>match(x.Received,x.ExpectedReceiptDate)).ToList();
            buckets.Add(new ReceiptBucketVm(key,label,matched.Count,matched.Sum(x=>x.Amount)));
        }
        AddBucket("received","Recebido",(received,expected)=>received);
        AddBucket("pending","A receber",(received,expected)=>!received);
        AddBucket("overdue","Em atraso",(received,expected)=>!received && expected<today);
        AddBucket("next7","Próximos 7 dias",(received,expected)=>!received && expected>=today && expected<=seven);
        var q=competence;
        if(!string.IsNullOrWhiteSpace(search)){
            var term=search.Trim();
            q=q.Where(x=>x.RevenueItemName.Contains(term)||(x.ReferenceName!=null&&x.ReferenceName.Contains(term)));
        }
        if(!string.IsNullOrWhiteSpace(paymentMethod))q=q.Where(x=>x.PaymentMethod==paymentMethod);
        if(status=="received")q=q.Where(x=>x.Received);
        if(status=="pending")q=q.Where(x=>!x.Received);
        if(!string.IsNullOrWhiteSpace(group)){
            q=group switch {
                "received"=>q.Where(x=>x.Received),
                "pending"=>q.Where(x=>!x.Received),
                "overdue"=>q.Where(x=>!x.Received && x.ExpectedReceiptDate<today),
                "next7"=>q.Where(x=>!x.Received && x.ExpectedReceiptDate>=today && x.ExpectedReceiptDate<=seven),
                _=>q
            };
        }
        const int pageSize=100;
        var total=await q.CountAsync();
        var totalPages=Math.Max(1,(int)Math.Ceiling(total/(double)pageSize));
        if(page>totalPages)page=totalPages;
        var rows=await q.OrderByDescending(x=>x.Date).ThenByDescending(x=>x.Id)
            .Skip((page-1)*pageSize).Take(pageSize).ToListAsync();
        return View(new RevenueListVm{Rows=rows,Search=search,PaymentMethod=paymentMethod,
            Year=selectedYear,Month=selectedMonth,Today=today,Status=status,Group=group,Buckets=buckets,
            Page=page,TotalRows=total,PageSize=pageSize});
    }
    [HttpGet] public async Task<IActionResult> Create(){var vm=new RevenueInput{ReferenceDate=TodayBrasilia()};await Options(vm);return View("Form",vm);}
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(RevenueInput input){
        Validate(input,true);if(!ModelState.IsValid){await Options(input);return View("Form",input);}
        var referenceDate=input.ReferenceDate!.Value.Date;
        var historicalMonth=new DateTime(TodayBrasilia().Year,TodayBrasilia().Month,1);
        if(input.IsRecurring && referenceDate<historicalMonth && !input.ConfirmHistoricalRecurrence){
            ModelState.AddModelError(nameof(input.ConfirmHistoricalRecurrence),
                "Confirme a criação de uma série mensal com início anterior ao mês atual.");
            await Options(input);return View("Form",input);
        }
        var name=input.ItemName=="__new__"?input.NewItemName!.Trim():input.ItemName.Trim();
        await using var tx=await db.Database.BeginTransactionAsync();
        await ActivateItem(name);
        Guid? id=null;
        if(input.IsRecurring){
            var serie=new RecurringRevenueSeries{UserId=current.Id,RevenueItemName=name,Amount=input.Amount,
                PaymentMethod=input.PaymentMethod,ReferenceName=input.ReferenceName,Notes=input.Notes,StartDate=referenceDate,ReceiptDay=input.ExpectedReceiptDate?.Day,
                ReceiptMonthOffset=input.ExpectedReceiptDate.HasValue ? (input.ExpectedReceiptDate.Value.Year-referenceDate.Year)*12+input.ExpectedReceiptDate.Value.Month-referenceDate.Month : 0,
                FutureReceived=false};
            db.RevenueSeries.Add(serie);id=serie.Id;
            recurrence.Revision(current.Id,serie.Id,"revenue",serie.StartDate,
                new RevenueSnapshot(name,input.Amount,input.PaymentMethod,input.ReferenceName,input.Notes,
                    serie.ReceiptDay,serie.ReceiptMonthOffset,serie.FutureReceived));
        }
        var entry=new RevenueEntry{UserId=current.Id,RevenueItemName=name,Amount=input.Amount,
            PaymentMethod=input.PaymentMethod,ReferenceName=input.ReferenceName,Notes=input.Notes,Date=referenceDate,Received=input.Received,ExpectedReceiptDate=input.ExpectedReceiptDate?.Date,
            ReceivedDate=input.Received?(input.ReceivedDate?.Date??TodayBrasilia()):null,
            RecurringSeriesId=id,RecurringOccurrenceKey=id is null?null:RecurringService.Key(referenceDate)};
        db.Revenues.Add(entry);
        await db.SaveChangesAsync();
        audit.Add("CREATE","RevenueEntry",entry.Id,new {name,input.Amount,input.PaymentMethod,input.IsRecurring,ReferenceDate=referenceDate,SeriesId=id});
        await db.SaveChangesAsync();await tx.CommitAsync();
        var amountLabel=input.Amount.ToString("C",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        var monthLabel=referenceDate.ToString("MMMM/yyyy",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        TempData["Success"]=input.IsRecurring
            ?$"Receita mensal de {amountLabel} registrada a partir de {monthLabel}. Confira a primeira ocorrência abaixo."
            :$"Receita de {amountLabel} registrada em {monthLabel}. Confira o lançamento abaixo.";
        return RedirectToAction(nameof(Index),new{year=referenceDate.Year,month=referenceDate.Month});
    }
    [HttpGet] public async Task<IActionResult> Edit(long id){
        var row=await db.Revenues.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        var vm=new RevenueInput{Id=row.Id,ItemName=row.RevenueItemName,Amount=row.Amount,PaymentMethod=row.PaymentMethod,
            ReferenceName=row.ReferenceName,Notes=row.Notes,Received=row.Received,ExpectedReceiptDate=row.ExpectedReceiptDate,
            ReceivedDate=row.ReceivedDate,ReferenceDate=row.Date,ExistingRecurring=row.RecurringSeriesId is not null};
        await Options(vm);return View("Form",vm);
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(long id,RevenueInput input,string? scope){
        Validate(input);
        var row=await db.Revenues.FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        if(!ModelState.IsValid){
            input.Id=id;input.ExistingRecurring=row.RecurringSeriesId!=null;
            await Options(input);return View("Form",input);
        }
        if(row.RecurringSeriesId!=null && scope is not ("single" or "future")){
            ModelState.AddModelError("scope","Escolha se a alteração vale apenas para este mês ou também para os seguintes.");
            input.Id=id;input.ExistingRecurring=true;await Options(input);return View("Form",input);
        }
        var referenceDate=input.ReferenceDate!.Value.Date;
        if(row.RecurringSeriesId!=null){
            if(referenceDate.Year!=row.Date.Year || referenceDate.Month!=row.Date.Month)
                ModelState.AddModelError(nameof(input.ReferenceDate),
                    "Para manter a série mensal correta, uma ocorrência recorrente só pode mudar de dia dentro do mesmo mês.");
            if(scope=="future" && referenceDate!=row.Date.Date)
                ModelState.AddModelError(nameof(input.ReferenceDate),
                    "Para alterar a data, escolha Somente neste mês. A data-base das ocorrências futuras permanece protegida.");
        }
        if(!ModelState.IsValid){
            input.Id=id;input.ExistingRecurring=row.RecurringSeriesId!=null;
            await Options(input);return View("Form",input);
        }
        var originalDate=row.Date.Date;
        var name=input.ItemName=="__new__"?input.NewItemName!.Trim():input.ItemName.Trim();
        await using var tx=await db.Database.BeginTransactionAsync();
        await ActivateItem(name);
        if(row.RecurringSeriesId is Guid seriesId){
            var serie=await db.RevenueSeries.FirstOrDefaultAsync(x=>x.Id==seriesId&&x.UserId==current.Id);
            if(serie is null)return NotFound();
            if(scope=="single"){
                Apply(row,name,input);
                row.Date=referenceDate;
                audit.Add("UPDATE","RecurringRevenueOccurrence",row.Id,new {
                    seriesId,month=RecurringService.Key(originalDate),scope,input.Amount,name,
                    PreviousReferenceDate=originalDate,NewReferenceDate=referenceDate
                });
            } else {
                var future=await db.Revenues.Where(x=>x.UserId==current.Id&&x.RecurringSeriesId==seriesId&&x.Date>=row.Date).ToListAsync();
                var monthOffset=input.ExpectedReceiptDate.HasValue ? (input.ExpectedReceiptDate.Value.Year-row.Date.Year)*12+input.ExpectedReceiptDate.Value.Month-row.Date.Month : 0;
                var selectedWasReceived=row.Received;
                var selectedReceivedDate=row.ReceivedDate;
                foreach(var entry in future){
                    // A recurring scope updates existing materialized months as well as
                    // future occurrences generated through SeriesRevision snapshots.
                    // Do not reuse one actual receipt date for different months.
                    Apply(entry,name,input,false);
                    entry.ExpectedReceiptDate=input.ExpectedReceiptDate.HasValue?
                        RecurringService.RecurringDueDate(entry.Date,input.ExpectedReceiptDate.Value.Day,monthOffset):null;
                    entry.Received=input.Received;
                    entry.ReceivedDate=!input.Received?null:
                        entry.Id==row.Id?(input.ReceivedDate?.Date??(selectedWasReceived?selectedReceivedDate:TodayBrasilia())):
                        entry.ReceivedDate;
                }
                serie.FutureReceived=input.Received;
                serie.RevenueItemName=name;serie.Amount=input.Amount;serie.PaymentMethod=input.PaymentMethod;
                serie.ReferenceName=input.ReferenceName;serie.Notes=input.Notes;serie.UpdatedAt=DateTime.UtcNow;
                serie.ReceiptDay=input.ExpectedReceiptDate?.Day;serie.ReceiptMonthOffset=monthOffset;
                // Later revisions must not re-apply an older amount when future months are generated.
                var from=RecurringService.Month(row.Date);
                var later=await db.Revisions.Where(x=>x.UserId==current.Id&&x.SeriesId==seriesId&&x.Kind=="revenue"&&x.EffectiveMonth>from).ToListAsync();
                foreach(var revision in later)
                    recurrence.Revision(current.Id,seriesId,"revenue",revision.EffectiveMonth,
                        new RevenueSnapshot(name,input.Amount,input.PaymentMethod,input.ReferenceName,input.Notes,serie.ReceiptDay,serie.ReceiptMonthOffset,serie.FutureReceived));
                recurrence.Revision(current.Id,seriesId,"revenue",row.Date,
                    new RevenueSnapshot(name,input.Amount,input.PaymentMethod,input.ReferenceName,input.Notes,serie.ReceiptDay,serie.ReceiptMonthOffset,serie.FutureReceived));
                audit.Add("UPDATE","RecurringRevenueSeries",seriesId,new {effective=row.Date,scope,input.Amount,name,updatedFutureRevisions=later.Count});
            }
        } else {
            Apply(row,name,input);
            row.Date=referenceDate;
            audit.Add("UPDATE","RevenueEntry",row.Id,new {
                input.Amount,name,PreviousReferenceDate=originalDate,NewReferenceDate=referenceDate
            });
        }
        await db.SaveChangesAsync();await tx.CommitAsync();
        TempData["Success"]="Receita atualizada no mês de referência selecionado.";
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Delete(long id){
        var entry=await db.Revenues.FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(entry is null)return NotFound();
        if(entry.RecurringSeriesId!=null){TempData["Error"]="Para uma receita que se repete mensalmente, use Parar lançamentos futuros.";return RedirectToAction("Index");}
        db.Revenues.Remove(entry);audit.Add("DELETE","RevenueEntry",id,new{entry.RevenueItemName,entry.Amount});
        await db.SaveChangesAsync();TempData["Success"]="Receita excluída.";return RedirectToAction("Index");
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> End(Guid id){
        var serie=await db.RevenueSeries.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id&&x.Active);
        if(serie is null)return NotFound();
        await recurrence.EndRevenueAsync(current.Id,id);TempData["Success"]="Repetição mensal interrompida. Lançamentos anteriores preservados; ocorrências futuras removidas.";return RedirectToAction("Index");
    }
    private void Validate(RevenueInput input,bool create=false){
        if(input.ReferenceDate is null || input.ReferenceDate.Value.Year is < 2000 or > 2100)
            ModelState.AddModelError(nameof(input.ReferenceDate),"Selecione uma data de referência entre 2000 e 2100.");
        if(input.ExpectedReceiptDate.HasValue && input.ExpectedReceiptDate.Value.Year is < 2000 or > 2100) ModelState.AddModelError(nameof(input.ExpectedReceiptDate),"Previsão inválida.");
        if(input.ReceivedDate.HasValue && input.ReceivedDate.Value.Year is < 2000 or > 2100) ModelState.AddModelError(nameof(input.ReceivedDate),"Data de recebimento inválida.");
        if(!input.Received && input.ExpectedReceiptDate==null)ModelState.AddModelError(nameof(input.ExpectedReceiptDate),"Informe a previsão de recebimento.");
        if(create && input.IsRecurring && input.ExpectedReceiptDate==null)ModelState.AddModelError(nameof(input.ExpectedReceiptDate),"Informe a previsão mensal para a receita recorrente.");
        if(!input.Received && input.ReceivedDate!=null)ModelState.AddModelError(nameof(input.ReceivedDate),"Somente receitas recebidas podem ter data de recebimento.");
        if(!Methods.Contains(input.PaymentMethod))ModelState.AddModelError(nameof(input.PaymentMethod),"Forma de recebimento inválida.");
        if(input.ItemName=="__new__"&&string.IsNullOrWhiteSpace(input.NewItemName))ModelState.AddModelError(nameof(input.NewItemName),"Informe o novo item.");
    }
    private async Task ActivateItem(string name){
        var item=await db.RevenueItems.FirstOrDefaultAsync(x=>x.UserId==current.Id&&x.Name==name);
        if(item is null)db.RevenueItems.Add(new RevenueItem{UserId=current.Id,Name=name,Price=0,Active=true});
        else item.Active=true;
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(long id){
        var row=await db.Revenues.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        var receivedDate=TodayBrasilia();
        await using var tx=await db.Database.BeginTransactionAsync();
        var affected=await db.Revenues.Where(x=>x.Id==id&&x.UserId==current.Id&&!x.Received)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Received,true)
                .SetProperty(x=>x.ReceivedDate,(DateTime?)receivedDate));
        if(affected==1){
            audit.Add("RECEIVE","RevenueEntry",row.Id,new{row.Amount,row.Date,row.ExpectedReceiptDate,ReceivedDate=receivedDate});
            await db.SaveChangesAsync();await tx.CommitAsync();
            TempData["Success"]="Recebimento confirmado. O valor agora aparece entre as receitas recebidas.";
            TempData["UndoRevenueId"]=id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }else{
            TempData["Error"]="Esta receita já consta como recebida. Nenhuma alteração foi realizada.";
        }
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> UndoReceive(long id){
        var row=await db.Revenues.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync();
        var affected=await db.Revenues.Where(x=>x.Id==id&&x.UserId==current.Id&&x.Received)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Received,false)
                .SetProperty(x=>x.ReceivedDate,(DateTime?)null));
        if(affected==1){
            audit.Add("UNRECEIVE","RevenueEntry",row.Id,new{
                row.Amount,row.Date,row.ExpectedReceiptDate,PreviousReceived=true,
                PreviousReceivedDate=row.ReceivedDate,CurrentReceived=false
            });
            await db.SaveChangesAsync();await tx.CommitAsync();
            TempData["Success"]="Recebimento desfeito. Esta receita voltou para 'A receber' e deixou de constar como recebida.";
        }else{
            TempData["Error"]="A receita já está pendente de recebimento. Nenhuma alteração foi realizada.";
        }
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }
    private static void Apply(RevenueEntry e,string name,RevenueInput i,bool includeReceipt=true){
        e.RevenueItemName=name;e.Amount=i.Amount;e.PaymentMethod=i.PaymentMethod;
        e.ReferenceName=i.ReferenceName;e.Notes=i.Notes;
        e.ExpectedReceiptDate=i.ExpectedReceiptDate?.Date;
        if(includeReceipt){
            if(i.Received && !e.Received)e.ReceivedDate=i.ReceivedDate?.Date??TodayBrasilia();
            else if(!i.Received)e.ReceivedDate=null;
            else if(i.ReceivedDate.HasValue)e.ReceivedDate=i.ReceivedDate.Value.Date;
            e.Received=i.Received;
        }
    }
}