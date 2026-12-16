using Atlas.Data;
using Atlas.Domain;
using Atlas.Services;
using Atlas.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace SchiMoney.Web.Controllers;
[Authorize]
public class ExpensesController(FinanceDbContext db,CurrentUser current,AuditService audit,RecurringService recurrence) : Controller {
    public static readonly string[] DefaultCategories=["Alimentação","Aluguel","Compras","Contabilidade","Energia","Impostos","Infraestrutura","Marketing","Material","Outros","Serviços","Software","Transporte"];
    private static readonly string[] Methods=["Pix","Dinheiro","Débito","Crédito","Transferência","Boleto"];
    private static DateTime TodayBrasilia() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).Date;
    private async Task Options(ExpenseInput vm){
        var existing=await db.Expenses.AsNoTracking().Where(x=>x.UserId==current.Id).Select(x=>x.Category).Distinct().ToListAsync();
        vm.Categories=DefaultCategories.Concat(existing).Concat(new[]{vm.Category}).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x=>x).ToList();
    }
    [HttpGet] public async Task<IActionResult> Index(string? search,string? status,string? category,string? expenseType,string? paymentMethod,int? year,int? month,string? dueGroup,
        string[]? statuses,string[]? includeCategories,string[]? excludeCategories,string[]? expenseTypes,string[]? paymentMethods,
        bool categorySelection=false,string[]? selectedCategories=null){
        if(year is < 2000 or > 2100 || month is < 1 or > 12)return BadRequest();
        if(status is not (null or "" or "paid" or "pending"))return BadRequest();
        if(dueGroup is not (null or "" or "overdue" or "today" or "next3" or "later" or "undated"))return BadRequest();

        // The legacy single-value query parameters remain valid for bookmarks,
        // notifications and links created before the multi-select interface.
        static List<string> Selected(string[]? values) => (values??Array.Empty<string>())
            .Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim())
            .Distinct(StringComparer.Ordinal).ToList();
        var selectedStatuses=Selected(statuses);
        var explicitCategorySelection=categorySelection || selectedCategories?.Length>0;
        var selectedIncluded=Selected(explicitCategorySelection?selectedCategories:includeCategories);
        var selectedExcluded=explicitCategorySelection?new List<string>():Selected(excludeCategories);
        var selectedTypes=Selected(expenseTypes);
        var selectedMethods=Selected(paymentMethods);
        if(selectedStatuses.Count==0&&!string.IsNullOrWhiteSpace(status))selectedStatuses.Add(status);
        if(!explicitCategorySelection&&selectedIncluded.Count==0&&!string.IsNullOrWhiteSpace(category))selectedIncluded.Add(category.Trim());
        if(selectedTypes.Count==0&&!string.IsNullOrWhiteSpace(expenseType))selectedTypes.Add(expenseType.Trim());
        if(selectedMethods.Count==0&&!string.IsNullOrWhiteSpace(paymentMethod))selectedMethods.Add(paymentMethod.Trim());
        if(selectedStatuses.Any(x=>x is not ("paid" or "pending")) ||
           selectedTypes.Any(x=>x is not ("Fixa" or "Variável")) ||
           selectedMethods.Any(x=>!Methods.Contains(x)) ||
           selectedIncluded.Concat(selectedExcluded).Any(x=>x.Length>100) ||
           selectedIncluded.Count>(explicitCategorySelection?1024:100) ||
           new[]{selectedStatuses.Count,selectedExcluded.Count,selectedTypes.Count,selectedMethods.Count}.Any(x=>x>100))
            return BadRequest();

        // Accounting competence controls the table and its filters. The due-date
        // cards intentionally continue summarizing all pending items in that month.
        var brasilia=TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var today=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,brasilia).Date;
        var selectedYear=year??today.Year;
        var selectedMonth=month??today.Month;
        var first=new DateTime(selectedYear,selectedMonth,1);
        var next=first.AddMonths(1);
        await recurrence.EnsureThroughAsync(current.Id,next.AddDays(-1));

        var competence=db.Expenses.AsNoTracking()
            .Where(x=>x.UserId==current.Id && x.Date>=first && x.Date<next);
        var pending=await competence.Where(x=>!x.Paid)
            .Select(x=>new {x.DueDate,x.Amount}).ToListAsync();
        var threeDays=today.AddDays(3);
        var buckets=new List<DueBucketVm>();
        void AddBucket(string key,string label,Func<DateTime?,bool> match){
            var matches=pending.Where(x=>match(x.DueDate)).ToList();
            buckets.Add(new DueBucketVm(key,label,matches.Count,matches.Sum(x=>x.Amount)));
        }
        AddBucket("overdue","Vencidas",d=>d.HasValue && d.Value.Date<today);
        AddBucket("today","Vencem hoje",d=>d.HasValue && d.Value.Date==today);
        AddBucket("next3","Próximos 3 dias",d=>d.HasValue && d.Value.Date>today && d.Value.Date<=threeDays);
        AddBucket("later","Demais vencimentos",d=>d.HasValue && d.Value.Date>threeDays);
        AddBucket("undated","Sem vencimento",d=>!d.HasValue);

        var q=competence;
        if(!string.IsNullOrWhiteSpace(search))q=q.Where(x=>x.Description.Contains(search.Trim()));
        if(selectedStatuses.Count==1)q=q.Where(x=>x.Paid==(selectedStatuses[0]=="paid"));
        // One visible category checklist. An explicit empty selection is not "all".
        // Legacy include/exclude links remain compatible.
        q=ExpenseCategoryFilter.Apply(q,explicitCategorySelection,selectedIncluded,selectedExcluded);
        if(selectedTypes.Count>0)q=q.Where(x=>selectedTypes.Contains(x.ExpenseType));
        if(selectedMethods.Count>0)q=q.Where(x=>selectedMethods.Contains(x.PaymentMethod));
        if(!string.IsNullOrWhiteSpace(dueGroup)){
            q=q.Where(x=>!x.Paid);
            q=dueGroup switch {
                "overdue"=>q.Where(x=>x.DueDate!=null && x.DueDate<today),
                "today"=>q.Where(x=>x.DueDate==today),
                "next3"=>q.Where(x=>x.DueDate>today && x.DueDate<=threeDays),
                "later"=>q.Where(x=>x.DueDate>threeDays),
                "undated"=>q.Where(x=>x.DueDate==null),
                _=>q
            };
        }
        // Aggregate in SQL BEFORE limiting the visible table to 500 records.
        // Totals always cover every matching entry, paid or pending.
        var totals=await q.GroupBy(x=>1).Select(g=>new {
            Count=g.Count(),
            Amount=g.Sum(x=>x.Amount),
            PaidAmount=g.Sum(x=>x.Paid?x.Amount:0m),
            PendingAmount=g.Sum(x=>!x.Paid?x.Amount:0m)
        }).FirstOrDefaultAsync();
        var rows=await q.OrderByDescending(x=>x.Date).ThenByDescending(x=>x.Id).Take(500).ToListAsync();
        var categorySource=db.Expenses.AsNoTracking().Where(x=>x.UserId==current.Id);
        var categories=await categorySource.Select(x=>x.Category).Distinct().OrderBy(x=>x).ToListAsync();
        var categoryRestriction=explicitCategorySelection||selectedIncluded.Count>0||selectedExcluded.Count>0;
        // Resolve the visible selection using the same SQL predicate/collation as the totals.
        var checkedCategories=categoryRestriction
            ? await ExpenseCategoryFilter.Apply(categorySource,explicitCategorySelection,selectedIncluded,selectedExcluded)
                .Select(x=>x.Category).Distinct().OrderBy(x=>x).ToListAsync()
            : categories.ToList();
        var categoryFilterActive=checkedCategories.Count!=categories.Count ||
            (explicitCategorySelection&&selectedIncluded.Count==0) ||
            (categoryRestriction&&checkedCategories.Count==0);
        var activeSeries=await db.ExpenseSeries.AsNoTracking().Where(x=>x.UserId==current.Id&&x.Active)
            .Select(x=>x.Id).ToListAsync();
        return View(new ExpenseListVm{Rows=rows,Search=search,Status=status,Category=category,
            Year=selectedYear,Month=selectedMonth,DueGroup=dueGroup,DueBuckets=buckets,
            Categories=categories,ActiveSeries=activeSeries.ToHashSet(),ExpenseType=expenseType,PaymentMethod=paymentMethod,
            SelectedStatuses=selectedStatuses,IncludedCategories=selectedIncluded,ExcludedCategories=selectedExcluded,
            SelectedCategories=checkedCategories,CategoryFilterActive=categoryFilterActive,
            SelectedExpenseTypes=selectedTypes,SelectedPaymentMethods=selectedMethods,
            FilteredCount=totals?.Count??0,FilteredTotal=totals?.Amount??0m,
            FilteredPaidTotal=totals?.PaidAmount??0m,FilteredPendingTotal=totals?.PendingAmount??0m});
    }
    [HttpGet] public async Task<IActionResult> Create(){var vm=new ExpenseInput{ReferenceDate=TodayBrasilia()};await Options(vm);return View("Form",vm);}
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Save(ExpenseInput input){
        Validate(input,true);
        if(!ModelState.IsValid){await Options(input);return View("Form",input);}
        var category=input.Category=="__new__"?input.NewCategory!.Trim():input.Category;
        var referenceDate=input.ReferenceDate!.Value.Date;
        // Keep payment-method rules unchanged: credit starts in the following month,
        // boleto starts on its explicitly selected first bill date.
        var firstPostingDate=input.PaymentMethod switch {
            "Crédito"=>referenceDate.AddMonths(1),
            "Boleto"=>input.FirstBillDate!.Value.Date,
            _=>referenceDate
        };
        var isInstallment=ExpenseInstallmentRules.IsInstallment(input.IsRecurring,input.PaymentMethod,input.Installments);
        if(firstPostingDate.Year>2100 ||
           (isInstallment && firstPostingDate.AddMonths(input.Installments-1).Year>2100)){
            ModelState.AddModelError(nameof(input.ReferenceDate),"O calendário dos lançamentos deve terminar até dezembro de 2100.");
        }
        var historicalMonth=new DateTime(TodayBrasilia().Year,TodayBrasilia().Month,1);
        if(input.IsRecurring && firstPostingDate<historicalMonth && !input.ConfirmHistoricalRecurrence){
            ModelState.AddModelError(nameof(input.ConfirmHistoricalRecurrence),
                "Confirme a criação de uma série mensal com início anterior ao mês atual.");
        }
        if(!ModelState.IsValid){await Options(input);return View("Form",input);}
        await using var tx=await db.Database.BeginTransactionAsync();
        if(input.IsRecurring){
            var start=firstPostingDate;
            var series=new RecurringExpenseSeries{UserId=current.Id,Description=input.Description.Trim(),Category=category,
                ExpenseType=input.ExpenseType,Amount=input.Amount,PaymentMethod=input.PaymentMethod,
                StartDate=start,OriginalReferenceDate=referenceDate,Notes=input.Notes,DueDay=input.DueDate?.Day,
                DueMonthOffset=input.DueDate.HasValue ? (input.DueDate.Value.Year-start.Year)*12+input.DueDate.Value.Month-start.Month : 0};
            db.ExpenseSeries.Add(series);
            recurrence.Revision(current.Id,series.Id,"expense",start,new ExpenseSnapshot(series.Description,
                series.Category,series.ExpenseType,series.Amount,series.PaymentMethod,series.Notes,series.DueDay,series.DueMonthOffset));
            db.Expenses.Add(New(input,category,start,false,series.Id,RecurringService.Key(start)));
            // Em pagamento comum respeita a indicação Já paga na ocorrência inicial.
            if(input.PaymentMethod is not ("Crédito" or "Boleto"))db.Expenses.Local.Last().Paid=input.Paid;
            audit.Add("CREATE","RecurringExpenseSeries",series.Id,new{input.Amount,ReferenceDate=referenceDate,start,category});
        } else if(isInstallment){
            var group=Guid.NewGuid();var first=firstPostingDate;
            for(var i=0;i<input.Installments;i++){
                var date=RecurringService.OccurrenceDate(first,new DateTime(first.Year,first.Month,1).AddMonths(i));
                var entry=New(input,category,date,ExpenseInstallmentRules.IsPaidAtCreation(input.PaymentMethod,input.Paid,i),null,null);
                entry.InstallmentGroupId=group;entry.InstallmentNumber=i+1;entry.InstallmentTotal=input.Installments;
                entry.DueDate=input.DueDate.HasValue?RecurringService.OccurrenceDate(input.DueDate.Value,new DateTime(input.DueDate.Value.Year,input.DueDate.Value.Month,1).AddMonths(i)):null;
                db.Expenses.Add(entry);
            }
            audit.Add("CREATE","ExpenseInstallments",group,new{input.Amount,input.Installments,ReferenceDate=referenceDate,first,category});
        } else {
            var entry=New(input,category,referenceDate,input.Paid,null,null);db.Expenses.Add(entry);
            audit.Add("CREATE","ExpenseEntry","new",new{input.Amount,category,ReferenceDate=referenceDate});
        }
        await db.SaveChangesAsync();await tx.CommitAsync();
        var displayedDate=isInstallment||input.IsRecurring?firstPostingDate:referenceDate;
        var value=input.Amount.ToString("C",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        var month=displayedDate.ToString("MMMM/yyyy",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        TempData["Success"]=isInstallment
            ?$"Parcelamento registrado: {input.Installments} parcela(s) de {value}, iniciando em {month}. Confira as parcelas abaixo."
            :input.IsRecurring
                ?$"Despesa mensal de {value} registrada, com início em {month}. Confira a primeira ocorrência abaixo."
                :$"Despesa de {value} registrada em {month}. Confira o lançamento abaixo.";
        return RedirectToAction(nameof(Index),new{year=displayedDate.Year,month=displayedDate.Month});
    }
    [HttpGet] public async Task<IActionResult> Edit(long id){
        var x=await db.Expenses.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(x is null)return NotFound();
        if(x.InstallmentGroupId is Guid groupId)return RedirectToAction(nameof(Installments),new{id=groupId});
        ViewData["OriginalReferenceDate"]=x.OriginalReferenceDate;
        var vm=new ExpenseInput{Id=x.Id,Description=x.Description,Category=x.Category,ExpenseType=x.ExpenseType,
            Amount=x.Amount,PaymentMethod=x.PaymentMethod,Paid=x.Paid,Notes=x.Notes,DueDate=x.DueDate,
            ReferenceDate=x.Date,ExistingRecurring=x.RecurringSeriesId!=null};
        await Options(vm);return View("Form",vm);
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Update(long id,ExpenseInput input,string? scope){
        Validate(input,false);
        var row=await db.Expenses.FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        ViewData["OriginalReferenceDate"]=row.OriginalReferenceDate;
        if(!ModelState.IsValid){
            input.Id=id;input.ExistingRecurring=row.RecurringSeriesId!=null;
            await Options(input);return View("Form",input);
        }
        if(row.RecurringSeriesId!=null && scope is not ("single" or "future")){
            ModelState.AddModelError("scope","Escolha se a alteração vale apenas para este mês ou também para os seguintes.");
            input.Id=id;input.ExistingRecurring=true;await Options(input);return View("Form",input);
        }
        if(row.InstallmentGroupId is Guid groupId)return RedirectToAction(nameof(Installments),new{id=groupId});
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
        var cat=input.Category=="__new__"?input.NewCategory!.Trim():input.Category;
        await using var tx=await db.Database.BeginTransactionAsync();
        if(row.RecurringSeriesId is Guid seriesId){
            var series=await db.ExpenseSeries.FirstOrDefaultAsync(x=>x.Id==seriesId&&x.UserId==current.Id);
            if(series is null)return NotFound();
            if(scope=="single"){
                Apply(row,input,cat,true);
                row.Date=referenceDate;
                audit.Add("UPDATE","RecurringExpenseOccurrence",row.Id,new {
                    seriesId,month=RecurringService.Key(originalDate),scope,input.Amount,cat,input.Paid,
                    PreviousReferenceDate=originalDate,NewReferenceDate=referenceDate
                });
            } else {
                var future=await db.Expenses.Where(x=>x.UserId==current.Id&&x.RecurringSeriesId==seriesId&&x.Date>=row.Date).ToListAsync();
                foreach(var entry in future){
                    Apply(entry,input,cat,false);
                    entry.DueDate=input.DueDate.HasValue
                        ?RecurringService.RecurringDueDate(entry.Date,input.DueDate.Value.Day,
                            (input.DueDate.Value.Year-row.Date.Year)*12+input.DueDate.Value.Month-row.Date.Month)
                        :null;
                }
                row.Paid=input.Paid;
                series.DueDay=input.DueDate?.Day;
                series.DueMonthOffset=input.DueDate.HasValue ? (input.DueDate.Value.Year-row.Date.Year)*12+input.DueDate.Value.Month-row.Date.Month : 0;
                series.Description=input.Description.Trim();series.Category=cat;series.ExpenseType=input.ExpenseType;
                series.Amount=input.Amount;series.PaymentMethod=input.PaymentMethod;series.Notes=input.Notes;series.UpdatedAt=DateTime.UtcNow;
                // Later revisions must not restore an older amount when subsequent months are generated.
                var from=RecurringService.Month(row.Date);
                var later=await db.Revisions.Where(x=>x.UserId==current.Id&&x.SeriesId==seriesId&&x.Kind=="expense"&&x.EffectiveMonth>from).ToListAsync();
                foreach(var revision in later)
                    recurrence.Revision(current.Id,seriesId,"expense",revision.EffectiveMonth,
                        new ExpenseSnapshot(input.Description.Trim(),cat,input.ExpenseType,input.Amount,input.PaymentMethod,input.Notes,series.DueDay,series.DueMonthOffset));
                recurrence.Revision(current.Id,seriesId,"expense",row.Date,new ExpenseSnapshot(series.Description,
                    cat,input.ExpenseType,input.Amount,input.PaymentMethod,input.Notes,series.DueDay));
                audit.Add("UPDATE","RecurringExpenseSeries",seriesId,new{effective=row.Date,scope,input.Amount,cat,updatedFutureRevisions=later.Count});
            }
        } else {
            Apply(row,input,cat,true);
            row.Date=referenceDate;
            audit.Add("UPDATE","ExpenseEntry",id,new{
                input.Amount,cat,input.Paid,PreviousReferenceDate=originalDate,NewReferenceDate=referenceDate
            });
        }
        await db.SaveChangesAsync();await tx.CommitAsync();
        TempData["Success"]="Despesa atualizada no mês de referência selecionado.";
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }

    // A group represents one purchase. Editing it updates every still-unpaid
    // installment atomically, while never rewriting paid amounts or dates.
    [HttpGet] public async Task<IActionResult> Installments(Guid id){
        var rows=await db.Expenses.AsNoTracking()
            .Where(x=>x.UserId==current.Id&&x.InstallmentGroupId==id)
            .OrderBy(x=>x.InstallmentNumber).ToListAsync();
        if(rows.Count==0)return NotFound();
        var initial=rows.FirstOrDefault(x=>!x.Paid)??rows[0];
        var first=rows[0];
        var vm=new InstallmentGroupInput {
            GroupId=id,Description=initial.Description,Category=initial.Category,
            ExpenseType=initial.ExpenseType,Amount=initial.Amount,
            PaymentMethod=initial.PaymentMethod,Notes=initial.Notes,
            FirstInstallmentDate=first.Date,ReferenceDate=ExpenseReferenceDates.ForGroup(rows),FirstDueDate=first.DueDate,Installments=rows.Max(x=>x.InstallmentTotal??rows.Count)
        };
        await PopulateInstallmentOptions(vm,rows);
        return View(vm);
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveInstallments(Guid id,InstallmentGroupInput input){
        input.GroupId=id;
        if(!Methods.Contains(input.PaymentMethod))
            ModelState.AddModelError(nameof(input.PaymentMethod),"Forma de pagamento inválida.");
        if(input.ExpenseType is not ("Fixa" or "Variável"))
            ModelState.AddModelError(nameof(input.ExpenseType),"Tipo de despesa inválido.");
        if(input.Category=="__new__"&&string.IsNullOrWhiteSpace(input.NewCategory))
            ModelState.AddModelError(nameof(input.NewCategory),"Informe a nova categoria.");
        if(input.FirstDueDate.HasValue && input.FirstDueDate.Value.Year is < 2000 or > 2100)
            ModelState.AddModelError(nameof(input.FirstDueDate),"Informe um vencimento válido.");
        if(input.ReferenceDate.HasValue && input.ReferenceDate.Value.Year is < 2000 or > 2100)
            ModelState.AddModelError(nameof(input.ReferenceDate),"Informe uma data de referência válida.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var rows=await db.Expenses.Where(x=>x.UserId==current.Id&&x.InstallmentGroupId==id)
            .OrderBy(x=>x.InstallmentNumber).ToListAsync();
        if(rows.Count==0)return NotFound();
        // Competence is internal: do not accept a posting date from the edit form.
        input.FirstInstallmentDate=rows[0].Date.Date;
        ModelState.Remove(nameof(input.FirstInstallmentDate));
        if(input.FirstInstallmentDate.Year is < 2000 or > 2100)
            ModelState.AddModelError("", "A competência registrada é inválida. Nenhum registro foi alterado.");
        if(rows.Any(x=>x.InstallmentNumber is null)||
           !rows.Select(x=>x.InstallmentNumber!.Value).SequenceEqual(Enumerable.Range(1,rows.Count))){
            ModelState.AddModelError("","Este parcelamento tem parcelas ausentes ou fora de sequência. Nenhum registro foi alterado.");
        }
        var paid=rows.Where(x=>x.Paid).ToList();
        var lastPaid=paid.Count==0?0:paid.Max(x=>x.InstallmentNumber!.Value);
        if(input.Installments<lastPaid)
            ModelState.AddModelError(nameof(input.Installments),
                $"Não é possível reduzir para {input.Installments}: a parcela {lastPaid} já está paga.");
        if(input.Installments>0&&input.FirstInstallmentDate.Year is >= 2000 and <= 2100){
            for(var n=lastPaid+1;n<=input.Installments;n++){
                var date=RecurringService.OccurrenceDate(input.FirstInstallmentDate,
                    new DateTime(input.FirstInstallmentDate.Year,input.FirstInstallmentDate.Month,1).AddMonths(n-1));
                if(paid.Any(x=>x.Date>=date)){
                    ModelState.AddModelError(nameof(input.FirstInstallmentDate),
                        "O calendário registrado contém parcelas pendentes anteriores a um pagamento já realizado.");
                    break;
                }
            }
        }
        if(!ModelState.IsValid){
            await PopulateInstallmentOptions(input,rows);
            return View("Installments",input);
        }

        var category=input.Category=="__new__"?input.NewCategory!.Trim():input.Category.Trim();
        var oldCount=rows.Count;
        var oldAmount=rows.Where(x=>!x.Paid).Select(x=>(decimal?)x.Amount).FirstOrDefault()
            ??rows[0].Amount;
        var oldFirstDate=rows[0].Date;
        var previousReference=ExpenseReferenceDates.ForGroup(rows);
        var originalReference=input.ReferenceDate?.Date??previousReference;
        var byNumber=rows.ToDictionary(x=>x.InstallmentNumber!.Value);
        var removed=0;
        var created=0;
        for(var number=1;number<=Math.Max(oldCount,input.Installments);number++){
            byNumber.TryGetValue(number,out var existing);
            if(number>input.Installments){
                if(existing is not null&&!existing.Paid){db.Expenses.Remove(existing);removed++;}
                continue;
            }
            var date=RecurringService.OccurrenceDate(input.FirstInstallmentDate,
                new DateTime(input.FirstInstallmentDate.Year,input.FirstInstallmentDate.Month,1).AddMonths(number-1));
            if(existing is null){
                db.Expenses.Add(new ExpenseEntry {
                    UserId=current.Id,InstallmentGroupId=id,InstallmentNumber=number,
                    InstallmentTotal=input.Installments,Description=input.Description.Trim(),
                    Category=category,ExpenseType=input.ExpenseType,Amount=input.Amount,
                    PaymentMethod=input.PaymentMethod,Date=date,OriginalReferenceDate=originalReference,Paid=false,Notes=input.Notes,
                    DueDate=input.FirstDueDate.HasValue?RecurringService.OccurrenceDate(input.FirstDueDate.Value,new DateTime(input.FirstDueDate.Value.Year,input.FirstDueDate.Value.Month,1).AddMonths(number-1)):null,
                    CreatedAt=DateTime.UtcNow
                });
                created++;
            } else {
                // Paid installments retain all their original financial details.
                existing.InstallmentTotal=input.Installments;
                // Only purchase reference metadata may be completed/corrected, not paid posting dates.
                if(input.ReferenceDate.HasValue)existing.OriginalReferenceDate=originalReference;
                if(existing.Paid)continue;
                existing.Description=input.Description.Trim();
                existing.Category=category;
                existing.ExpenseType=input.ExpenseType;
                existing.Amount=input.Amount;
                existing.PaymentMethod=input.PaymentMethod;
                // Existing competence remains unchanged when editing other purchase data.
                existing.DueDate=input.FirstDueDate.HasValue?RecurringService.OccurrenceDate(input.FirstDueDate.Value,new DateTime(input.FirstDueDate.Value.Year,input.FirstDueDate.Value.Month,1).AddMonths(number-1)):null;
                existing.Notes=input.Notes;
            }
        }
        audit.Add("UPDATE","ExpenseInstallments",id,new {
            PreviousCount=oldCount,NewCount=input.Installments,
            PreviousPendingAmount=oldAmount,NewPendingAmount=input.Amount,
            PreviousFirstDate=oldFirstDate,NewFirstDate=input.FirstInstallmentDate,
            PreviousPurchaseReference=previousReference,NewPurchaseReference=originalReference,
            PaidProtected=paid.Count,Created=created,Removed=removed,
            Category=category,PaymentMethod=input.PaymentMethod
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        TempData["Success"]=$"Parcelamento atualizado. {created} parcela(s) adicionada(s), {removed} removida(s). Pagamentos existentes preservados.";
        return RedirectToAction(nameof(Index));
    }

    private async Task PopulateInstallmentOptions(InstallmentGroupInput input,List<ExpenseEntry> rows){
        ViewData["OriginalReferenceDate"]=ExpenseReferenceDates.ForGroup(rows);
        input.CurrentInstallments=rows.Count;
        input.PaidCount=rows.Count(x=>x.Paid);
        input.LastPaidNumber=rows.Where(x=>x.Paid).Select(x=>x.InstallmentNumber??0).DefaultIfEmpty(0).Max();
        input.PaidAmountTotal=rows.Where(x=>x.Paid).Sum(x=>x.Amount);
        var existing=await db.Expenses.AsNoTracking().Where(x=>x.UserId==current.Id)
            .Select(x=>x.Category).Distinct().ToListAsync();
        input.Categories=DefaultCategories.Concat(existing)
            .Concat(new[]{input.Category}).Where(x=>!string.IsNullOrWhiteSpace(x)&&x!="__new__")
            .Distinct().OrderBy(x=>x).ToList();
    }


    // Bulk status updates affect only the selected entries, never entire installment/recurrence groups.
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkUpdate(long[]? ids,string? operation,string? returnUrl){
        IActionResult Back() => !string.IsNullOrWhiteSpace(returnUrl)
            && Url.IsLocalUrl(returnUrl)
            && (returnUrl.Equals("/Expenses",StringComparison.OrdinalIgnoreCase)
                || returnUrl.StartsWith("/Expenses?",StringComparison.OrdinalIgnoreCase)
                || returnUrl.StartsWith("/Expenses/Index",StringComparison.OrdinalIgnoreCase))
            ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
        if(operation is not ("paid" or "pending"))return BadRequest();
        if(ids is null || ids.Length==0){
            TempData["Error"]="Selecione pelo menos uma despesa.";
            return Back();
        }
        var selectedIds=ids.Distinct().ToArray();
        if(selectedIds.Length>500 || selectedIds.Any(id=>id<=0))return BadRequest();
        var paid=operation=="paid";
        await using var tx=await db.Database.BeginTransactionAsync();
        var selected=await db.Expenses.AsNoTracking()
            .Where(x=>x.UserId==current.Id && selectedIds.Contains(x.Id))
            .Select(x=>new{x.Id,x.Paid,x.Amount,x.Date}).ToListAsync();
        if(selected.Count!=selectedIds.Length){
            await tx.RollbackAsync();
            TempData["Error"]="Uma ou mais despesas selecionadas não foram encontradas. Nenhum status foi alterado.";
            return Back();
        }
        var changed=selected.Where(x=>x.Paid!=paid).ToList();
        if(changed.Count==0){
            await tx.RollbackAsync();
            TempData["Error"]=paid?"Todas as despesas selecionadas já estão pagas.":"Todas as despesas selecionadas já estão pendentes.";
            return Back();
        }
        var changeIds=changed.Select(x=>x.Id).ToArray();
        var affected=await db.Expenses.Where(x=>x.UserId==current.Id && changeIds.Contains(x.Id) && x.Paid!=paid)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Paid,paid));
        if(affected!=changed.Count){
            await tx.RollbackAsync();
            TempData["Error"]="O status de uma despesa mudou durante a operação. Nenhuma alteração em lote foi concluída.";
            return Back();
        }
        foreach(var row in changed)
            audit.Add(paid?"PAY":"UNPAY","ExpenseEntry",row.Id,
                new{row.Amount,row.Date,PreviousPaid=row.Paid,CurrentPaid=paid,Bulk=true});
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        TempData["Success"]=paid
            ?$"{affected} despesa(s) marcada(s) como paga(s)."
            :$"{affected} despesa(s) marcada(s) como pendente(s).";
        return Back();
    }

    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Pay(long id){
        var row=await db.Expenses.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync();
        var affected=await db.Expenses.Where(x=>x.Id==id&&x.UserId==current.Id&&!x.Paid)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Paid,true));
        if(affected==1){
            audit.Add("PAY","ExpenseEntry",row.Id,new{row.Amount,row.Date});
            await db.SaveChangesAsync();await tx.CommitAsync();
            TempData["Success"]="Despesa marcada como paga. O valor agora aparece entre as despesas quitadas.";
            TempData["UndoExpenseId"]=id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }else{
            TempData["Error"]="Esta despesa já consta como paga. Nenhuma alteração foi realizada.";
        }
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }

    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> UndoPay(long id){
        var row=await db.Expenses.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync();
        var affected=await db.Expenses.Where(x=>x.Id==id&&x.UserId==current.Id&&x.Paid)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Paid,false));
        if(affected==1){
            audit.Add("UNPAY","ExpenseEntry",row.Id,new{row.Amount,row.Date,PreviousPaid=true,CurrentPaid=false});
            await db.SaveChangesAsync();await tx.CommitAsync();
            TempData["Success"]="Pagamento desfeito. Esta despesa voltou a ficar pendente.";
        }else{
            TempData["Error"]="A despesa já está pendente. Nenhuma alteração foi realizada.";
        }
        return RedirectToAction(nameof(Index),new{year=row.Date.Year,month=row.Date.Month});
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Delete(long id){
        var row=await db.Expenses.FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(row is null)return NotFound();
        if(row.InstallmentGroupId!=null){TempData["Error"]="Para excluir ou ajustar parcelas, use Gerenciar parcelamento.";return RedirectToAction("Index");}
        if(row.RecurringSeriesId!=null){TempData["Error"]="Para uma despesa que se repete mensalmente, use Parar lançamentos futuros.";return RedirectToAction("Index");}
        db.Expenses.Remove(row);audit.Add("DELETE","ExpenseEntry",id,new{row.Amount,row.Description});
        await db.SaveChangesAsync();TempData["Success"]="Despesa excluída.";return RedirectToAction("Index");
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> End(Guid id){
        if(!await db.ExpenseSeries.AnyAsync(x=>x.UserId==current.Id&&x.Id==id&&x.Active))return NotFound();
        await recurrence.EndExpenseAsync(current.Id,id);TempData["Success"]="Repetição mensal interrompida. Lançamentos anteriores preservados; ocorrências futuras removidas.";return RedirectToAction("Index");
    }
    private void Validate(ExpenseInput x,bool create){
        if(x.ReferenceDate is null || x.ReferenceDate.Value.Year is < 2000 or > 2100)
            ModelState.AddModelError(nameof(x.ReferenceDate),"Selecione uma data de referência entre 2000 e 2100.");
        if(x.FirstBillDate.HasValue && x.FirstBillDate.Value.Year is < 2000 or > 2100)
            ModelState.AddModelError(nameof(x.FirstBillDate),"Informe uma data válida para o primeiro boleto.");
        if(!Methods.Contains(x.PaymentMethod))ModelState.AddModelError(nameof(x.PaymentMethod),"Forma de pagamento inválida.");
        if(x.ExpenseType is not("Fixa" or "Variável"))ModelState.AddModelError(nameof(x.ExpenseType),"Tipo de despesa inválido.");
        if(x.Category=="__new__"&&string.IsNullOrWhiteSpace(x.NewCategory))ModelState.AddModelError(nameof(x.NewCategory),"Informe a nova categoria.");
        if(x.DueDate.HasValue && (x.DueDate.Value.Year<2000 || x.DueDate.Value.Year>2100))ModelState.AddModelError(nameof(x.DueDate),"Data de vencimento inválida.");
        if(create&&x.PaymentMethod=="Boleto"&&x.FirstBillDate is null)ModelState.AddModelError(nameof(x.FirstBillDate),"Informe a data do primeiro boleto.");
        if(create&&(x.Installments is < 1 or > 120))
            ModelState.AddModelError(nameof(x.Installments),"Informe entre 1 e 120 parcelas.");
        if(create&&x.IsRecurring&&x.Installments>1)
            ModelState.AddModelError(nameof(x.Installments),"Escolha parcelamento ou repetição mensal, não os dois.");
    }
    private ExpenseEntry New(ExpenseInput x,string category,DateTime date,bool paid,Guid? series,string? key) =>
        new(){UserId=current.Id,Description=x.Description.Trim(),Category=category,ExpenseType=x.ExpenseType,
            Amount=x.Amount,PaymentMethod=x.PaymentMethod,Date=date,OriginalReferenceDate=x.ReferenceDate?.Date,DueDate=x.DueDate?.Date,Paid=paid,
            Notes=x.Notes,RecurringSeriesId=series,RecurringOccurrenceKey=key};
    private static void Apply(ExpenseEntry e,ExpenseInput x,string category,bool includePaid){
        e.Description=x.Description.Trim();e.Category=category;e.ExpenseType=x.ExpenseType;
        e.Amount=x.Amount;e.PaymentMethod=x.PaymentMethod;e.Notes=x.Notes;e.DueDate=x.DueDate?.Date;
        if(includePaid)e.Paid=x.Paid;
    }
}