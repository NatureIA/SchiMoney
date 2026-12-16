using System.Globalization;
using System.Text.RegularExpressions;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Services;

// Executive-only answers from SQL aggregates. No transaction rows, external AI or generated SQL.
public sealed class AtlasLocalQueryService(
    FinanceDbContext db, CurrentUser user, ILogger<AtlasLocalQueryService> log)
{
    private static readonly CultureInfo Br=CultureInfo.GetCultureInfo("pt-BR");
    private sealed record Totals(int Count,decimal Total,decimal Completed,decimal Maximum,decimal Minimum);
    private sealed record Bucket(string Label,int Count,decimal Total,decimal Completed=0m);
    // Only aggregate periods and totals are returned to the chat. No ledger rows.
    private sealed record StatementMetric(string Label,decimal Value,string Tone="neutral",string Format="money");
    private sealed record StatementRow(string Label,decimal[] Values);

    private static List<string> StatementPeriods(AtlasQueryState p,IEnumerable<string> observed){
        if(p.AllTime)return observed.Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToList();
        var periods=new List<string>();
        if(p.GroupBy=="year"){
            for(var y=p.From.Year;y<=p.To.Year;y++)
                periods.Add(y.ToString(CultureInfo.InvariantCulture));
        } else {
            var from=new DateTime(p.From.Year,p.From.Month,1);
            var to=new DateTime(p.To.Year,p.To.Month,1);
            for(var m=from;m<=to;m=m.AddMonths(1))
                periods.Add(m.ToString("yyyy-MM",CultureInfo.InvariantCulture));
        }
        return periods;
    }

    private static string StatementLabel(string key,bool years){
        if(years)return key;
        var parts=key.Split('-');
        var month=int.Parse(parts[1],CultureInfo.InvariantCulture);
        var year=int.Parse(parts[0],CultureInfo.InvariantCulture);
        var date=new DateTime(year,month,1);
        var shortMonth=Br.DateTimeFormat.GetAbbreviatedMonthName(date.Month).TrimEnd('.');
        return char.ToUpper(shortMonth[0],Br)+shortMonth[1..]+"/"+date.Year;
    }

    private static object PeriodStatement(AtlasQueryState p,Totals sum,List<Bucket> groups,bool isExpense){
        var years=p.GroupBy=="year";
        var byPeriod=groups.ToDictionary(g=>years?g.Label:
            g.Label[3..]+"-"+g.Label[..2],StringComparer.Ordinal);
        var periods=StatementPeriods(p,byPeriod.Keys);
        const int maxDisplayed=60;
        var rows=periods.Take(maxDisplayed).Select(key=>{
            var g=byPeriod.GetValueOrDefault(key);
            var total=g?.Total??0m;
            var completed=g?.Completed??0m;
            return new StatementRow(StatementLabel(key,years),
                [total,completed,total-completed]);
        }).ToArray();
        var status=p.Status=="pending"?" • pendentes":
            p.Status=="completed"?(isExpense?" • pagas":" • recebidas"):"";
        var title=isExpense?"Extrato de despesas":"Extrato de receitas";
        return new {
            title,
            subtitle=Period(p)+" • por "+DateMeaning(p)+status,
            metrics=new[]{
                new StatementMetric("Total",sum.Total),
                new StatementMetric(isExpense?"Pagas":"Recebidas",sum.Completed),
                new StatementMetric("Pendentes",sum.Total-sum.Completed)
            },
            columns=new[]{"Período","Total",isExpense?"Pagas":"Recebidas","Pendentes"},
            rows,
            truncated=periods.Count>rows.Length,
            totalPeriods=periods.Count,
            note="Valores agregados dos lançamentos cadastrados. Nenhuma transação individual é exibida."
        };
    }
    private static readonly Totals Empty=new(0,0,0,0,0);
    private static string Money(decimal value)=>value.ToString("C",Br);
    private static DateTime Today()=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).Date;
    private string FirstName => user.Name.Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"";
    private string Address => string.IsNullOrWhiteSpace(FirstName)?"":", "+FirstName;
    private static string MonthName(DateTime d)=>Br.DateTimeFormat.GetMonthName(d.Month);
    private static string Period(AtlasQueryState p)=>p.AllTime?"todo o histórico registrado":
        p.From==p.To?p.From.ToString("dd/MM/yyyy",Br):
        p.From.Day==1 && p.To==new DateTime(p.From.Year,p.From.Month,
            DateTime.DaysInMonth(p.From.Year,p.From.Month))
                ?MonthName(p.From)+" de "+p.From.Year:
        p.From.Month==1 && p.From.Day==1 && p.To.Month==12 && p.To.Day==31 &&
            p.From.Year==p.To.Year?"o ano de "+p.From.Year:
        p.From.ToString("dd/MM/yyyy",Br)+" a "+p.To.ToString("dd/MM/yyyy",Br);
    private static string DateMeaning(AtlasQueryState p)=>p.DateField switch {
        "due"=>"vencimento","expected"=>"previsão de recebimento",
        "received"=>"recebimento",_=>"competência"
    };
    private static string KindName(AtlasQueryState p, int count){
        var noun=p.Kind=="revenue"?(count==1?"receita":"receitas"):
            count==1?"despesa":"despesas";
        if(p.Kind=="expense" && p.ExpenseTypes.Count==1){
            if(p.ExpenseTypes[0]=="Fixa")noun+=count==1?" fixa":" fixas";
            if(p.ExpenseTypes[0]=="Variável")noun+=count==1?" variável":" variáveis";
        }
        if(p.Obligation=="installment")noun+=" parceladas";
        if(p.Obligation=="recurring")noun+=" recorrentes";
        return noun;
    }
    private static string ActionDescription(AtlasQueryState p){
        var status=p.Status=="pending"?" pendentes":p.Status=="completed"
            ?p.Kind=="expense"?" pagas":" recebidas":"";
        return status+" por "+DateMeaning(p);
    }
    private static bool Social(string text,string firstName,out string answer){
        var q=AtlasMacroParser.Normalize(text);
        var salutation=Regex.Match(q,
            @"^\s*(?:(?:bom dia|boa tarde|boa noite|oi|ola|opa|e ai|tudo bem|tudo bom|como vai)\s*[,!?.]*\s*)+");
        var who=string.IsNullOrEmpty(firstName)?"":", "+firstName;
        var tail=salutation.Success?q[salutation.Length..].Trim(' ','.','!','?',','):"";
        if(salutation.Success && (tail.Length==0 || tail=="atlas"||tail==AtlasMacroParser.Normalize(firstName))){
            var greet=AtlasMacroParser.Has(salutation.Value,"bom dia")?"Bom dia":
                AtlasMacroParser.Has(salutation.Value,"boa tarde")?"Boa tarde":
                AtlasMacroParser.Has(salutation.Value,"boa noite")?"Boa noite":"Olá";
            answer=greet+who+"! O que gostaria de consultar nas suas finanças?";
            return true;
        }
        if(Regex.IsMatch(q,@"^(?:(?:muito )?obrigad[oa]|valeu|agradeco|grat[oa])[!.?]*$")){
            answer="Por nada"+who+"! Se precisar de outro resumo financeiro, é só perguntar.";
            return true;
        }
        if(Regex.IsMatch(q,@"^(?:tchau|ate logo|ate mais|falou)[!.?]*$")){
            answer="Até mais"+who+"!";return true;
        }
        answer="";return false;
    }

    public async Task<object> AskAsync(string question,AtlasQueryState? previous,CancellationToken ct){
        if(Social(question,FirstName,out var welcome))return new{answer=welcome};
        var cats=await db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id)
            .Select(x=>x.Category).Distinct().Take(200).ToListAsync(ct);
        var expenseMethods=await db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id)
            .Select(x=>x.PaymentMethod).Distinct().Take(30).ToListAsync(ct);
        var incomeMethods=await db.Revenues.AsNoTracking().Where(x=>x.UserId==user.Id)
            .Select(x=>x.PaymentMethod).Distinct().Take(30).ToListAsync(ct);
        var goalNames=await db.Goals.AsNoTracking().Where(x=>x.UserId==user.Id)
            .Select(x=>x.Name).Distinct().Take(100).ToListAsync(ct);
        var today=Today();
        var parsed=AtlasMacroParser.Interpret(question,previous,today,cats,
            expenseMethods.Concat(incomeMethods).Distinct().ToArray(),goalNames);
        if(parsed.Clarification is {Length:>0})return new{clarification=parsed.Clarification};
        var p=parsed.Plan;
        if(p is null)return new{clarification="Pode reformular sua consulta financeira?"};
        // Do not trust the previous-query state sent back from the browser.
        if(p.From.Year is <2000 or >2100||p.To.Year is <2000 or >2100||p.From>p.To||
           p.CompareFrom?.Year is <2000 or >2100||p.CompareTo?.Year is <2000 or >2100||
           p.IncludeCategories.Count>40||p.ExcludeCategories.Count>40||
           p.IncludeMethods.Count>12||p.ExcludeMethods.Count>12||p.ExpenseTypes.Count>3||
           p.Search.Length>100||
           p.IncludeCategories.Concat(p.ExcludeCategories).Any(c=>!cats.Contains(c))||
           p.IncludeMethods.Concat(p.ExcludeMethods).Any(m=>!expenseMethods.Concat(incomeMethods).Contains(m))||
           p.ExpenseTypes.Any(t=>t is not ("Fixa" or "Variável")))
            return new{clarification="Não consegui validar alguns critérios. Pode informar novamente o período e o tipo de consulta?"};
        try {
            return p.Kind switch {
                "expense"=>await Expenses(p,today,ct),
                "revenue"=>await Revenues(p,ct),
                "result"=>await FinancialResult(p,ct),
                "goals"=>await Goals(p,ct),
                _=>new{clarification="Você quer consultar despesas, receitas, resultado financeiro ou metas?"}
            };
        }catch(InvalidOperationException ex){
            log.LogWarning(ex,"Consulta financeira com critérios incompatíveis");
            return new{clarification="Não foi possível combinar esses critérios com segurança. Pode reformular a pergunta?"};
        }
    }
    private IQueryable<ExpenseEntry> ExpenseQuery(AtlasQueryState p,DateTime from,DateTime to,bool allTime,DateTime today){
        var q=db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id);
        if(!allTime){
            var end=to.AddDays(1);
            q=p.DateField=="due"?q.Where(x=>x.DueDate>=from&&x.DueDate<end):
                q.Where(x=>x.Date>=from&&x.Date<end);
        }
        if(p.DateField=="due")q=q.Where(x=>x.DueDate.HasValue);
        if(p.Status=="pending")q=q.Where(x=>!x.Paid);
        if(p.Status=="completed")q=q.Where(x=>x.Paid);
        if(p.Overdue)q=q.Where(x=>!x.Paid && x.DueDate.HasValue && x.DueDate.Value<today);
        if(p.IncludeCategories.Count>0)q=q.Where(x=>p.IncludeCategories.Contains(x.Category));
        if(p.ExcludeCategories.Count>0)q=q.Where(x=>!p.ExcludeCategories.Contains(x.Category));
        if(p.IncludeMethods.Count>0)q=q.Where(x=>p.IncludeMethods.Contains(x.PaymentMethod));
        if(p.ExcludeMethods.Count>0)q=q.Where(x=>!p.ExcludeMethods.Contains(x.PaymentMethod));
        if(p.ExpenseTypes.Count>0)q=q.Where(x=>p.ExpenseTypes.Contains(x.ExpenseType));
        if(p.Obligation=="installment")q=q.Where(x=>x.InstallmentGroupId!=null);
        if(p.Obligation=="recurring")q=q.Where(x=>x.RecurringSeriesId!=null);
        if(p.Search.Length>0)q=q.Where(x=>x.Description.Contains(p.Search));
        return q;
    }
    private IQueryable<RevenueEntry> RevenueQuery(AtlasQueryState p,DateTime from,DateTime to,bool allTime){
        var q=db.Revenues.AsNoTracking().Where(x=>x.UserId==user.Id);
        if(!allTime){
            var end=to.AddDays(1);
            q=p.DateField switch{
                "expected"=>q.Where(x=>x.ExpectedReceiptDate>=from&&x.ExpectedReceiptDate<end),
                "received"=>q.Where(x=>x.ReceivedDate>=from&&x.ReceivedDate<end),
                _=>q.Where(x=>x.Date>=from&&x.Date<end)
            };
        }
        if(p.DateField=="expected")q=q.Where(x=>x.ExpectedReceiptDate.HasValue);
        if(p.DateField=="received")q=q.Where(x=>x.ReceivedDate.HasValue);
        if(p.Status=="pending")q=q.Where(x=>!x.Received);
        if(p.Status=="completed")q=q.Where(x=>x.Received);
        if(p.IncludeMethods.Count>0)q=q.Where(x=>p.IncludeMethods.Contains(x.PaymentMethod));
        if(p.ExcludeMethods.Count>0)q=q.Where(x=>!p.ExcludeMethods.Contains(x.PaymentMethod));
        if(p.Obligation=="recurring")q=q.Where(x=>x.RecurringSeriesId!=null);
        if(p.Search.Length>0)q=q.Where(x=>x.RevenueItemName.Contains(p.Search));
        return q;
    }
    private static async Task<Totals> ExpenseTotals(IQueryable<ExpenseEntry> q,CancellationToken ct){
        var x=await q.GroupBy(_=>1).Select(g=>new {
            count=g.Count(),total=g.Sum(e=>e.Amount),
            completed=g.Sum(e=>e.Paid?e.Amount:0m),
            maximum=g.Max(e=>e.Amount),minimum=g.Min(e=>e.Amount)
        }).FirstOrDefaultAsync(ct);
        return x is null?Empty:new(x.count,x.total,x.completed,x.maximum,x.minimum);
    }
    private static async Task<Totals> RevenueTotals(IQueryable<RevenueEntry> q,CancellationToken ct){
        var x=await q.GroupBy(_=>1).Select(g=>new {
            count=g.Count(),total=g.Sum(e=>e.Amount),
            completed=g.Sum(e=>e.Received?e.Amount:0m),
            maximum=g.Max(e=>e.Amount),minimum=g.Min(e=>e.Amount)
        }).FirstOrDefaultAsync(ct);
        return x is null?Empty:new(x.count,x.total,x.completed,x.maximum,x.minimum);
    }
    private static string GroupText(List<Bucket> groups,string kind){
        if(groups.Count==0)return "";
        const int max=36;
        var ordered=groups.Take(max)
            .Select(g=>g.Label+": "+Money(g.Total)+" ("+g.Count+" "+kind+")");
        var remaining=groups.Count>max?
            "\nOutros "+(groups.Count-max)+" grupos omitidos para manter a resposta resumida.": "";
        return "\n"+string.Join("\n",ordered)+remaining;
    }
    private static async Task<List<Bucket>> ExpenseBuckets(IQueryable<ExpenseEntry> q,AtlasQueryState p,CancellationToken ct){
        if(p.GroupBy=="none")return [];
        if(p.GroupBy=="category"){
            var v=await q.GroupBy(x=>x.Category).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label,x.count,x.total)).ToList();
        }
        if(p.GroupBy=="method"){
            var v=await q.GroupBy(x=>x.PaymentMethod).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label,x.count,x.total)).ToList();
        }
        if(p.GroupBy=="type"){
            var v=await q.GroupBy(x=>x.ExpenseType).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label,x.count,x.total)).ToList();
        }
        if(p.GroupBy=="status"){
            var v=await q.GroupBy(x=>x.Paid).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label?"Pagas":"Pendentes",x.count,x.total)).ToList();
        }
        var due=p.DateField=="due";
        if(p.GroupBy=="month"||p.GroupBy=="year"){
            var v=await q.GroupBy(x=>new{
                Year=due?x.DueDate!.Value.Year:x.Date.Year,
                Month=due?x.DueDate!.Value.Month:x.Date.Month
            }).Select(g=>new {
                g.Key.Year,g.Key.Month,count=g.Count(),total=g.Sum(x=>x.Amount),
                completed=g.Sum(x=>x.Paid?x.Amount:0m)
            }).OrderBy(x=>x.Year).ThenBy(x=>x.Month).ToListAsync(ct);
            if(p.GroupBy=="year")return v.GroupBy(x=>x.Year)
                .Select(g=>new Bucket(g.Key.ToString(CultureInfo.InvariantCulture),
                    g.Sum(x=>x.count),g.Sum(x=>x.total),g.Sum(x=>x.completed))).ToList();
            return v.Select(x=>new Bucket(x.Month.ToString("D2",Br)+"/"+x.Year,
                x.count,x.total,x.completed)).ToList();
        }
        if(p.GroupBy=="day"){
            var v=await q.GroupBy(x=>due?x.DueDate!.Value.Date:x.Date.Date)
                .Select(g=>new {date=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)})
                .OrderBy(x=>x.date).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.date.ToString("dd/MM/yyyy",Br),x.count,x.total)).ToList();
        }
        return [];
    }
    private static async Task<List<Bucket>> RevenueBuckets(IQueryable<RevenueEntry> q,AtlasQueryState p,CancellationToken ct){
        if(p.GroupBy=="none")return [];
        if(p.GroupBy=="method"){
            var v=await q.GroupBy(x=>x.PaymentMethod).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label,x.count,x.total)).ToList();
        }
        if(p.GroupBy=="status"){
            var v=await q.GroupBy(x=>x.Received).Select(g=>new{
                label=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)
            }).OrderByDescending(x=>x.total).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.label?"Recebidas":"Pendentes",x.count,x.total)).ToList();
        }
        if(p.GroupBy=="month"||p.GroupBy=="year"){
            var expected=p.DateField=="expected";var received=p.DateField=="received";
            var v=await q.GroupBy(x=>new {
                Year=expected?x.ExpectedReceiptDate!.Value.Year:
                    received?x.ReceivedDate!.Value.Year:x.Date.Year,
                Month=expected?x.ExpectedReceiptDate!.Value.Month:
                    received?x.ReceivedDate!.Value.Month:x.Date.Month
            }).Select(g=>new {
                g.Key.Year,g.Key.Month,count=g.Count(),total=g.Sum(x=>x.Amount),
                completed=g.Sum(x=>x.Received?x.Amount:0m)
            }).OrderBy(x=>x.Year).ThenBy(x=>x.Month).ToListAsync(ct);
            if(p.GroupBy=="year")return v.GroupBy(x=>x.Year)
                .Select(g=>new Bucket(g.Key.ToString(CultureInfo.InvariantCulture),
                    g.Sum(x=>x.count),g.Sum(x=>x.total),g.Sum(x=>x.completed))).ToList();
            return v.Select(x=>new Bucket(x.Month.ToString("D2",Br)+"/"+x.Year,
                x.count,x.total,x.completed)).ToList();
        }
        if(p.GroupBy=="day"){
            var expected=p.DateField=="expected";var received=p.DateField=="received";
            var v=await q.GroupBy(x=>expected?x.ExpectedReceiptDate!.Value.Date:
                received?x.ReceivedDate!.Value.Date:x.Date.Date)
                .Select(g=>new {date=g.Key,count=g.Count(),total=g.Sum(x=>x.Amount)})
                .OrderBy(x=>x.date).ToListAsync(ct);
            return v.Select(x=>new Bucket(x.date.ToString("dd/MM/yyyy",Br),x.count,x.total)).ToList();
        }
        return [];
    }
    private static string Difference(decimal current,decimal earlier){
        var diff=current-earlier;
        if(earlier==0)
            return diff==0?"Sem variação entre os períodos.":
                "Diferença de "+Money(diff)+"; percentual indisponível porque a base anterior é zero.";
        var percent=Math.Round(diff/Math.Abs(earlier)*100,1);
        return (diff>=0?"Aumento de ":"Redução de ")+Money(Math.Abs(diff))+
            " ("+Math.Abs(percent).ToString("N1",Br)+"%) em relação ao período comparado.";
    }
    private static string FinishSummary(AtlasQueryState p,Totals sum,string description,
        List<Bucket> groups,Totals? prior=null){
        var intro="Certo, entendi! ";
        var period=Period(p);
        var noun=KindName(p,sum.Count);
        var context=ActionDescription(p);
        var text=intro;
        if(sum.Count==0){
            text+="Não encontrei "+noun+context+" em "+period+".";
        } else if(p.Metric=="count"){
            text+="Há "+sum.Count+" "+noun+context+" em "+period+".";
        } else if(p.Metric=="largest"||p.Metric=="smallest"){
            var amount=p.Metric=="largest"?sum.Maximum:sum.Minimum;
            if(groups.Count>0){
                var best=p.Metric=="largest"?groups.OrderByDescending(g=>g.Total).First():
                    groups.OrderBy(g=>g.Total).First();
                text+="O "+(p.Metric=="largest"?"maior":"menor")+" grupo é "+best.Label+
                    ", com "+Money(best.Total)+" em "+period+".";
            } else {
                text+="O "+(p.Metric=="largest"?"maior":"menor")+" valor individual registrado entre "+
                    noun+" em "+period+" é "+Money(amount)+".";
            }
        } else if(p.Metric=="average"){
            var months=(p.To.Year-p.From.Year)*12+p.To.Month-p.From.Month+1;
            if(p.AllTime)months=0;
            if(months>1)
                text+="A média mensal de "+noun+" em "+period+" é "+Money(sum.Total/months)+
                    " ("+Money(sum.Total)+" em "+months+" meses).";
            else
                text+="A média por lançamento das "+noun+" em "+period+" é "+
                    Money(sum.Total/sum.Count)+".";
        } else {
            text+="Encontrei "+sum.Count+" "+noun+context+" em "+period+", totalizando "+Money(sum.Total)+".";
            if(p.Status=="all")text+=" "+description+": "+Money(sum.Completed)+
                "; pendentes: "+Money(sum.Total-sum.Completed)+".";
        }
        if(p.Compare && prior is not null){
            var basePeriod=p.CompareFrom?.ToString("dd/MM/yyyy",Br)+" a "+p.CompareTo?.ToString("dd/MM/yyyy",Br);
            text+="\nComparação com "+basePeriod+": "+Money(prior.Total)+". "+
                Difference(sum.Total,prior.Total);
        }
        if(p.GroupBy!="none" && groups.Count>0 && p.Metric is not("largest" or "smallest")){
            text+="\nResumo por "+(p.GroupBy switch{
                "month"=>"mês","year"=>"ano","day"=>"dia","category"=>"categoria",
                "method"=>"forma de pagamento","type"=>"tipo","status"=>"situação",_=>"grupo"
            })+":"+GroupText(groups,"lançamentos");
        }
        if(p.DateField=="due" && !p.AllTime && p.Status=="pending")
            text+=" Considera apenas valores pendentes com data de vencimento cadastrada.";
        if(p.DateField=="expected" && p.Status=="pending")
            text+=" Considera apenas receitas pendentes com previsão cadastrada.";
        return text;
    }

    private async Task<object> Expenses(AtlasQueryState p,DateTime today,CancellationToken ct){
        var q=ExpenseQuery(p,p.From,p.To,p.AllTime,today);
        var sum=await ExpenseTotals(q,ct);
        var groups=await ExpenseBuckets(q,p,ct);
        Totals? previous=null;
        if(p.Compare&&p.CompareFrom.HasValue&&p.CompareTo.HasValue)
            previous=await ExpenseTotals(ExpenseQuery(p,p.CompareFrom.Value,p.CompareTo.Value,false,today),ct);
        string answer;
        if(p.Metric=="share" && (p.IncludeCategories.Count>0||p.IncludeMethods.Count>0||p.ExpenseTypes.Count>0)){
            var basePlan=new AtlasQueryState{
                Kind=p.Kind,DateField=p.DateField,Status=p.Status,Overdue=p.Overdue,
                From=p.From,To=p.To,AllTime=p.AllTime,Obligation=p.Obligation
            };
            var total=await ExpenseTotals(ExpenseQuery(basePlan,p.From,p.To,p.AllTime,today),ct);
            var percentage=total.Total==0?0:Math.Round(sum.Total/total.Total*100,1);
            answer="Certo, entendi! As despesas selecionadas representam "+
                percentage.ToString("N1",Br)+"% do total de despesas em "+Period(p)+
                " ("+Money(sum.Total)+" de "+Money(total.Total)+").";
        }else if(p.Metric=="share"){
            return new{clarification="Para calcular uma participação percentual, indique a categoria, forma de pagamento ou tipo de despesa."};
        } else answer=FinishSummary(p,sum,"Pagas",groups,previous);
        if(p.GroupBy is "month" or "year" && p.Metric=="total" && !p.Compare){
            var report=PeriodStatement(p,sum,groups,true);
            return new {
                answer="Certo, entendi! Organizei o extrato de despesas de "+Period(p)+
                    " por "+(p.GroupBy=="month"?"mês":"ano")+".",
                report,queryState=p
            };
        }
        return new{answer,queryState=p};
    }

    private async Task<object> Revenues(AtlasQueryState p,CancellationToken ct){
        var q=RevenueQuery(p,p.From,p.To,p.AllTime);
        var sum=await RevenueTotals(q,ct);
        var groups=await RevenueBuckets(q,p,ct);
        Totals? previous=null;
        if(p.Compare&&p.CompareFrom.HasValue&&p.CompareTo.HasValue)
            previous=await RevenueTotals(RevenueQuery(p,p.CompareFrom.Value,p.CompareTo.Value,false),ct);
        if(p.Metric=="share")
            return new{clarification="Que receita ou forma de pagamento você quer comparar com o total?"};
        if(p.GroupBy is "month" or "year" && p.Metric=="total" && !p.Compare){
            var report=PeriodStatement(p,sum,groups,false);
            return new {
                answer="Certo, entendi! Organizei o extrato de receitas de "+Period(p)+
                    " por "+(p.GroupBy=="month"?"mês":"ano")+".",
                report,queryState=p
            };
        }
        return new{answer=FinishSummary(p,sum,"Recebidas",groups,previous),queryState=p};
    }

    private async Task<object> FinancialResult(AtlasQueryState p,CancellationToken ct){
        var rev=db.Revenues.AsNoTracking().Where(x=>x.UserId==user.Id);
        var exp=db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id);
        if(!p.AllTime){
            var end=p.To.AddDays(1);
            rev=rev.Where(x=>x.Date>=p.From&&x.Date<end);
            exp=exp.Where(x=>x.Date>=p.From&&x.Date<end);
        }
        var income=await RevenueTotals(rev,ct);
        var spending=await ExpenseTotals(exp,ct);
        var net=income.Total-spending.Total;
        var text="Certo, entendi! Em "+Period(p)+", as receitas registradas somam "+
            Money(income.Total)+" e as despesas "+Money(spending.Total)+
            ". Resultado por competência: "+Money(net)+
            (net>=0?" (positivo).":" (negativo).");
        if(income.Total>0)
            text+=" Margem: "+(net/income.Total*100).ToString("N1",Br)+"%.";
        if(p.Compare && p.CompareFrom.HasValue && p.CompareTo.HasValue){
            var before=p.CompareTo.Value.AddDays(1);
            var priorR=await RevenueTotals(db.Revenues.AsNoTracking().Where(x=>x.UserId==user.Id &&
                x.Date>=p.CompareFrom.Value && x.Date<before),ct);
            var priorE=await ExpenseTotals(db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id &&
                x.Date>=p.CompareFrom.Value && x.Date<before),ct);
            text+="\nPeríodo comparado: "+Money(priorR.Total-priorE.Total)+". "+
                Difference(net,priorR.Total-priorE.Total);
        }
        if(p.GroupBy=="month"||p.GroupBy=="year"){
            // A requested extrato is a financial statement, not one long chat paragraph.
            // Only SQL aggregate totals by month are sent to the browser.
            var incomeBuckets=await rev.GroupBy(x=>new{x.Date.Year,x.Date.Month})
                .Select(g=>new{g.Key.Year,g.Key.Month,amount=g.Sum(x=>x.Amount)})
                .ToListAsync(ct);
            var expenseBuckets=await exp.GroupBy(x=>new{x.Date.Year,x.Date.Month})
                .Select(g=>new{g.Key.Year,g.Key.Month,amount=g.Sum(x=>x.Amount)})
                .ToListAsync(ct);
            var years=p.GroupBy=="year";
            var observed=incomeBuckets.Select(x=>(x.Year,x.Month))
                .Concat(expenseBuckets.Select(x=>(x.Year,x.Month))).Distinct()
                .Select(x=>years?x.Year.ToString(CultureInfo.InvariantCulture):
                    new DateTime(x.Year,x.Month,1).ToString("yyyy-MM",CultureInfo.InvariantCulture));
            var periods=StatementPeriods(p,observed);
            const int maxDisplayed=60;
            var rows=periods.Take(maxDisplayed).Select(key=>{
                int y,m;
                if(years){
                    y=int.Parse(key,CultureInfo.InvariantCulture);
                    m=0;
                }else{
                    y=int.Parse(key[..4],CultureInfo.InvariantCulture);
                    m=int.Parse(key[5..],CultureInfo.InvariantCulture);
                }
                var incoming=incomeBuckets.Where(x=>x.Year==y&&(years||x.Month==m))
                    .Sum(x=>x.amount);
                var outgoing=expenseBuckets.Where(x=>x.Year==y&&(years||x.Month==m))
                    .Sum(x=>x.amount);
                return new StatementRow(StatementLabel(key,years),
                    [incoming,outgoing,incoming-outgoing]);
            }).ToArray();
            var metrics=new List<StatementMetric>{
                new("Receitas",income.Total),
                new("Despesas",spending.Total),
                new("Resultado",net,net>=0?"positive":"negative")
            };
            if(income.Total>0)
                metrics.Add(new StatementMetric("Margem",Math.Round(net/income.Total*100,1),
                    net>=0?"positive":"negative","percent"));
            var report=new{
                title="Extrato financeiro",
                subtitle=Period(p)+" • competência",
                metrics,
                columns=new[]{"Período","Receitas","Despesas","Resultado"},
                rows,
                truncated=periods.Count>rows.Length,
                totalPeriods=periods.Count,
                note="Resumo gerencial por competência; valores calculados a partir dos lançamentos, sem detalhamento individual."
            };
            var answer=(income.Count+spending.Count==0
                ?"Não encontrei lançamentos para "+Period(p)+". "
                :"Certo, entendi! ")+
                "Organizei o extrato financeiro de "+Period(p)+" por "+
                (years?"ano":"mês")+".";
            if(p.Compare){
                var at=text.IndexOf("Período comparado:",StringComparison.Ordinal);
                if(at>=0)answer+="\n"+text[at..];
            }
            return new{answer,report,queryState=p};
        } else if(p.GroupBy is "category" or "method" or "type" or "status" or "day")
            return new{clarification="Para o resultado financeiro geral, posso separar por mês ou ano. Para outras dimensões, consulte despesas ou receitas."};
        return new{answer=text,queryState=p};
    }

    private async Task<object> Goals(AtlasQueryState p,CancellationToken ct){
        var q=db.Goals.AsNoTracking().Where(x=>x.UserId==user.Id);
        if(p.GoalName.Length>0)q=q.Where(x=>x.Name==p.GoalName);
        // Goal periods use Deadline, not expense/revenue accounting competence.
        if(p.ExplicitPeriod && !p.AllTime){
            var end=p.To.AddDays(1);
            q=q.Where(x=>x.Deadline>=p.From&&x.Deadline<end);
        }
        if(p.Status=="completed")q=q.Where(x=>x.CurrentAmount>=x.TargetAmount);
        if(p.Status=="pending")q=q.Where(x=>x.CurrentAmount<x.TargetAmount);
        var v=await q.GroupBy(_=>1).Select(g=>new{
            count=g.Count(),target=g.Sum(x=>x.TargetAmount),current=g.Sum(x=>x.CurrentAmount)
        }).FirstOrDefaultAsync(ct);
        var qualifier=p.ExplicitPeriod&&!p.AllTime?" com prazo em "+Period(p):"";
        if(v is null)return new{
            answer="Não encontrei metas"+qualifier+" com esses critérios.",queryState=p
        };
        var remaining=Math.Max(0,v.target-v.current);
        var percent=v.target>0?Math.Round(v.current/v.target*100,1):0m;
        var subject=p.GoalName.Length>0?"A meta "+p.GoalName:"As "+v.count+" metas";
        var answer="Certo, entendi! "+subject+(p.GoalName.Length>0?" possui":" possuem")+
            " objetivo total de "+Money(v.target)+", valor acumulado de "+Money(v.current)+
            " e faltam "+Money(remaining)+" ("+percent.ToString("N1",Br)+"% atingido)"+
            qualifier+".";
        if(p.GroupBy is "month" or "year"){
            var byDate=await q.Where(x=>x.Deadline.HasValue)
                .GroupBy(x=>new{x.Deadline!.Value.Year,x.Deadline!.Value.Month})
                .Select(g=>new{g.Key.Year,g.Key.Month,count=g.Count(),
                    target=g.Sum(x=>x.TargetAmount),current=g.Sum(x=>x.CurrentAmount)})
                .OrderBy(x=>x.Year).ThenBy(x=>x.Month).ToListAsync(ct);
            if(p.GroupBy=="year"){
                var totals=byDate.GroupBy(x=>x.Year).Select(g=>new{
                    label=g.Key.ToString(CultureInfo.InvariantCulture),
                    count=g.Sum(x=>x.count),target=g.Sum(x=>x.target),current=g.Sum(x=>x.current)
                }).ToList();
                if(totals.Count>0)answer+="\nMetas por ano:";
                foreach(var m in totals.Take(36))
                    answer+="\n"+m.label+": "+m.count+" metas; objetivo "+Money(m.target)+
                        ", acumulado "+Money(m.current)+".";
                if(totals.Count>36)answer+="\nOutros anos omitidos.";
            }else{
                if(byDate.Count>0)answer+="\nMetas por mês de prazo:";
                foreach(var m in byDate.Take(36))
                    answer+="\n"+m.Month.ToString("D2",Br)+"/"+m.Year+
                        ": "+m.count+" metas; objetivo "+Money(m.target)+
                        ", acumulado "+Money(m.current)+".";
                if(byDate.Count>36)answer+="\nOutros meses omitidos.";
            }
        }
        return new{answer,queryState=p};
    }
}
