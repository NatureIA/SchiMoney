using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Atlas.Services;

// Semantic query plan: only known dimensions are passed to EF Core. Never accepts SQL.
public sealed class AtlasQueryState {
    public string Kind { get; set; } = "expense"; // expense, revenue, result, goals
    public string DateField { get; set; } = "date"; // date, due, expected, received
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public bool AllTime { get; set; }
    public bool ExplicitPeriod { get; set; }
    public string Status { get; set; } = "all"; // all, pending, completed
    public string GroupBy { get; set; } = "none"; // none, month, year, day, category, method, type, status
    public string Metric { get; set; } = "total"; // total, count, average, largest, smallest, share
    public bool Compare { get; set; }
    public DateTime? CompareFrom { get; set; }
    public DateTime? CompareTo { get; set; }
    public bool Overdue { get; set; }
    public string? Obligation { get; set; } // installment, recurring
    public List<string> IncludeCategories { get; set; } = [];
    public List<string> ExcludeCategories { get; set; } = [];
    public List<string> IncludeMethods { get; set; } = [];
    public List<string> ExcludeMethods { get; set; } = [];
    public List<string> ExpenseTypes { get; set; } = [];
    public string Search { get; set; } = "";
    public string GoalName { get; set; } = "";
}

public sealed record AtlasParsedQuery(AtlasQueryState? Plan, string? Clarification = null);

public static class AtlasMacroParser {
    private static readonly string[] Months=[
        "janeiro","fevereiro","marco","abril","maio","junho","julho",
        "agosto","setembro","outubro","novembro","dezembro"
    ];
    private const string MonthPattern=@"janeiro|jan|fevereiro|fev|marco|mar|abril|abr|maio|mai|junho|jun|julho|jul|agosto|ago|setembro|set|outubro|out|novembro|nov|dezembro|dez";
    private const string MonthToken=@"(?<![a-z])(?<m>janeiro|jan|fevereiro|fev|marco|mar|abril|abr|maio|mai|junho|jun|julho|jul|agosto|ago|setembro|set|outubro|out|novembro|nov|dezembro|dez)(?![a-z])(?:(?:\s+(?:de\s+)?|[/.-])(?<y>20\d{2}))?";
    private const string MonthNumber=@"(?<!\d)(?:mes\s*(?:de|do)?\s*|(?<!\d))(?<m>0?[1-9]|1[0-2])\s*[/.-]\s*(?<y>20\d{2}|\d{2})(?!\d)";
    private const string FullDate=@"(?<!\d)(?<d>[0-3]?\d)[/.-](?<m>[01]?\d)[/.-](?<y>20\d{2}|\d{2})(?!\d)";
    private const string IsoDate=@"(?<!\d)(?<y>20\d{2})-(?<m>[01]?\d)-(?<d>[0-3]?\d)(?!\d)";
    private static readonly CultureInfo Br=CultureInfo.GetCultureInfo("pt-BR");

    public static string Normalize(string text){
        var decomp=(text??"").Normalize(NormalizationForm.FormD);
        var b=new StringBuilder(decomp.Length);
        foreach(var c in decomp){
            if(CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)
                b.Append(char.ToLowerInvariant(c));
        }
        return Regex.Replace(b.ToString().Normalize(NormalizationForm.FormC),@"\s+"," ").Trim();
    }
    public static bool Has(string text,params string[] values) =>
        values.Any(v=>Regex.IsMatch(text,@"(?<![a-z0-9])"+Regex.Escape(v)+@"(?![a-z0-9])",
            RegexOptions.CultureInvariant));
    private static DateTime MonthStart(DateTime d)=>new(d.Year,d.Month,1);
    private static DateTime MonthEnd(DateTime d)=>MonthStart(d).AddMonths(1).AddDays(-1);
    private static bool HasRegex(string s,string pattern)=>Regex.IsMatch(s,pattern,RegexOptions.CultureInvariant);
    private static int Year(string text,int fallback){
        if(string.IsNullOrWhiteSpace(text))return fallback;
        var n=int.Parse(text,CultureInfo.InvariantCulture);
        return n<100?2000+n:n;
    }
    private static DateTime? SafeDate(int year,int month,int day){
        if(year is <2000 or >2100 || month is <1 or >12 ||
           day<1 || day>DateTime.DaysInMonth(year,month))return null;
        return new DateTime(year,month,day);
    }
    private static int MonthIndex(string input) {
        var name=input.ToLowerInvariant();
        for(var i=0;i<Months.Length;i++)
            if(Months[i].StartsWith(name,StringComparison.Ordinal))return i+1;
        return 0;
    }
    private static DateTime? DateFrom(Match m,int fallbackYear) {
        if(!m.Success)return null;
        var year=Year(m.Groups["y"].Value,fallbackYear);
        return SafeDate(year,int.Parse(m.Groups["m"].Value,CultureInfo.InvariantCulture),
            int.Parse(m.Groups["d"].Value,CultureInfo.InvariantCulture));
    }
    private static bool HasTimeTokens(string s)=>HasRegex(s,
        @"\b(?:20\d{2}|19\d{2}|hoje|amanha|ontem|dia|dias|semana|semanas|mes|meses|ano|anos|trimestre|semestre)\b") ||
        HasRegex(s,@"\b("+MonthPattern+@")\b") || HasRegex(s,@"\b\d{1,2}[/.-]\d{2,4}\b");

    // Dates are matched from most-specific to least-specific to prevent "janeiro de 2027"
    // from silently becoming the whole of 2027.
    private static AtlasParsedQuery? ParsePeriod(string s,DateTime today,AtlasQueryState p,bool follow){
        var year=today.Year;
        DateTime? start=null,end=null;
        var all=Has(s,"desde o inicio","historico completo","todo historico","todos os anos",
            "todos os meses","todos os periodos","desde sempre","todos os lancamentos",
            "geral desde o inicio","acumulado geral") ||
            HasRegex(s,@"\b(?:no geral|visao geral|historico geral)\b");
        if(all) {
            p.ExplicitPeriod=true;
            var inYear=Regex.Match(s,@"\b(?:de|do|ano|em)\s+(?<y>20\d{2})\b");
            if(inYear.Success){
                var y=int.Parse(inYear.Groups["y"].Value,CultureInfo.InvariantCulture);
                p.AllTime=false;p.From=new DateTime(y,1,1);p.To=new DateTime(y,12,31);
            }else{
                p.AllTime=true;p.From=new DateTime(2000,1,1);p.To=new DateTime(2100,12,31);
            }
            if(Has(s,"todos os meses","mes a mes","extrato de todos os meses"))p.GroupBy="month";
            if(Has(s,"todos os anos","ano a ano"))p.GroupBy="year";
            return null;
        }

        var fullDates=Regex.Matches(s,FullDate,RegexOptions.CultureInvariant);
        var isoDates=Regex.Matches(s,IsoDate,RegexOptions.CultureInvariant);
        var dateMatches=fullDates.Cast<Match>().Concat(isoDates.Cast<Match>())
            .OrderBy(m=>m.Index).ToList();
        if(dateMatches.Count>0){
            var a=DateFrom(dateMatches[0],year);
            if(a is null)return new(null,"Não reconheci a data. Qual dia, mês e ano deseja consultar?");
            var b=dateMatches.Count>1?DateFrom(dateMatches[1],year):null;
            if(dateMatches.Count>1){
                if(b is null)return new(null,"A segunda data parece inválida. Pode conferir?");
                start=a;end=b;
            } else if(Has(s,"ate","ate a data","ate o dia","antes de","antes do")){
                start=MonthStart(a.Value);end=a;
            } else if(Has(s,"a partir de","desde","depois de")){
                start=a;end=today>a?today:a;
            } else {start=a;end=a;}
        }
        if(start is null){
            // Full day using month name: dia 05 de janeiro de 2027.
            var namedDay=Regex.Match(s,@"\b(?:dia\s+)?(?<d>[0-3]?\d)\s+(?:de\s+)?(?<m>"+MonthPattern+@")(?:\s+(?:de\s+)?(?<y>20\d{2}))?\b");
            if(namedDay.Success) {
                var date=SafeDate(Year(namedDay.Groups["y"].Value,year),MonthIndex(namedDay.Groups["m"].Value),
                    int.Parse(namedDay.Groups["d"].Value,CultureInfo.InvariantCulture));
                if(date is null)return new(null,"Essa data não existe. Pode confirmar dia, mês e ano?");
                start=date;end=date;
                if(Has(s,"ate","antes de","antes do"))start=MonthStart(date.Value);
            }
        }

        var namedMonths=Regex.Matches(s,MonthToken).Cast<Match>().ToList();
        var numericMonths=Regex.Matches(s,MonthNumber).Cast<Match>().Where(m=>
            !dateMatches.Any(d=>m.Index>=d.Index && m.Index<d.Index+d.Length)).ToList();
        var monthWords=Regex.Matches(s,@"\b(?:mes\s+)(?<m>0?[1-9]|1[0-2])\b(?:\s+(?:de|do|ano)\s+(?<y>20\d{2}))?")
            .Cast<Match>().ToList();
        var monthRefs=new List<(int Index,int Month,int? Year)>();
        foreach(var m in namedMonths)
            monthRefs.Add((m.Index,MonthIndex(m.Groups["m"].Value),
                m.Groups["y"].Success?int.Parse(m.Groups["y"].Value,CultureInfo.InvariantCulture):null));
        foreach(var m in numericMonths)
            monthRefs.Add((m.Index,int.Parse(m.Groups["m"].Value,CultureInfo.InvariantCulture),
                Year(m.Groups["y"].Value,year)));
        foreach(var m in monthWords)
            if(!monthRefs.Any(x=>x.Index==m.Index))
                monthRefs.Add((m.Index,int.Parse(m.Groups["m"].Value,CultureInfo.InvariantCulture),
                    m.Groups["y"].Success?int.Parse(m.Groups["y"].Value,CultureInfo.InvariantCulture):null));
        // ISO-style year/month: 2027-01, 2027/01.
        var isoMonth=Regex.Match(s,@"\b(?<y>20\d{2})[-/](?<m>0?[1-9]|1[0-2])\b(?![-/\d])");
        if(isoMonth.Success && !dateMatches.Any(d=>isoMonth.Index>=d.Index&&
            isoMonth.Index<d.Index+d.Length) &&
            !monthRefs.Any(m=>m.Index==isoMonth.Index)){
            monthRefs.Add((isoMonth.Index,int.Parse(isoMonth.Groups["m"].Value,CultureInfo.InvariantCulture),
                int.Parse(isoMonth.Groups["y"].Value,CultureInfo.InvariantCulture)));
        }
        monthRefs=monthRefs.OrderBy(x=>x.Index).ToList();

        if(start is null && monthRefs.Count>0){
            var a=monthRefs[0];var b=monthRefs.Count>1?monthRefs[1]:a;
            var inYear=Regex.Match(s,@"\b20\d{2}\b");
            var contextYear=inYear.Success?int.Parse(inYear.Value,CultureInfo.InvariantCulture):year;
            var assumedYear=a.Year??b.Year??contextYear;
            var endYear=b.Year??a.Year??contextYear;
            var first=SafeDate(assumedYear,a.Month,1);
            var last=SafeDate(endYear,b.Month,1);
            if(first is null||last is null)return new(null,"O mês ou o ano informado é inválido.");
            if(monthRefs.Count>1){
                if(!Regex.IsMatch(s,@"\b(?:ate|entre|a|e|comparar|compare|versus|vs)\b"))
                    return new(null,"Quais meses você quer comparar ou somar?");
                if(Has(s,"comparar","compara","compare","comparacao","versus","vs","em relacao a")){
                    p.From=first.Value;p.To=MonthEnd(first.Value);p.AllTime=false;
                    p.Compare=true;p.CompareFrom=last.Value;p.CompareTo=MonthEnd(last.Value);
                    return null;
                }
                if(last<first)
                    return new(null,"O mês final é anterior ao inicial. Pode confirmar o intervalo?");
                start=first;end=MonthEnd(last.Value);
            } else { start=first;end=MonthEnd(first.Value); }
        }
        if(start is null){
            // "mês 1" with no explicit year; "mês 13" is rejected below.
            var bareNumber=Regex.Match(s,@"\bmes\s*(?:de|do)?\s*(?<m>\d{1,2})(?![/\d])\b");
            if(bareNumber.Success){
                var month=int.Parse(bareNumber.Groups["m"].Value,CultureInfo.InvariantCulture);
                if(month is <1 or >12)return new(null,"Informe um mês de 01 a 12.");
                var y=Regex.Match(s,@"\b(?:ano|de)\s+(20\d{2})\b");
                var yy=y.Success?int.Parse(y.Groups[1].Value,CultureInfo.InvariantCulture):year;
                start=new DateTime(yy,month,1);end=MonthEnd(start.Value);
            }
        }

        // Numeric day ranges: "do dia 10 ao dia 20", "entre o dia 5 e 15".
        if(start is null){
            var dayRange=Regex.Match(s,@"\b(?:entre|do?|de)\s+(?:o\s+)?dia\s+(?<a>[0-3]?\d)\s+(?:ate|a|e|ao)\s+(?:o\s+)?(?:dia\s+)?(?<b>[0-3]?\d)\b");
            if(dayRange.Success){
                var basis=follow && p.From.Year>=2000?p.From:today;
                var aa=SafeDate(basis.Year,basis.Month,int.Parse(dayRange.Groups["a"].Value,CultureInfo.InvariantCulture));
                var bb=SafeDate(basis.Year,basis.Month,int.Parse(dayRange.Groups["b"].Value,CultureInfo.InvariantCulture));
                if(aa is null||bb is null||aa>bb)return new(null,"Pode confirmar os dois dias do intervalo e o mês?");
                start=aa;end=bb;
            }
        }
        if(start is null){
            var until=Regex.Match(s,@"\b(?:ate|antes de|antes do)\s+(?:o\s+)?dia\s+(?<d>[0-3]?\d)\b");
            if(until.Success){
                var basis=follow && p.From.Year>=2000?p.From:today;
                var date=SafeDate(basis.Year,basis.Month,int.Parse(until.Groups["d"].Value,CultureInfo.InvariantCulture));
                if(date is null)return new(null,"Esse dia não existe no mês informado.");
                start=MonthStart(basis);end=date;
            }
        }
        if(start is null){
            var oneDay=Regex.Match(s,@"\b(?:no|para|do|dia|de)\s+dia\s+(?<d>[0-3]?\d)\b");
            if(!oneDay.Success)oneDay=Regex.Match(s,@"\bdia\s+(?<d>[0-3]?\d)\b");
            if(oneDay.Success){
                var basis=follow && p.From.Year>=2000?p.From:today;
                var date=SafeDate(basis.Year,basis.Month,int.Parse(oneDay.Groups["d"].Value,CultureInfo.InvariantCulture));
                if(date is null)return new(null,"Esse dia não existe no mês informado.");
                start=date;end=date;
            }
        }
        if(start is null){
            var pastDays=Regex.Match(s,@"\b(?<dir>ultim[oa]s?|proxim[oa]s?|passados?|seguintes?)\s+(?<n>\d{1,3})\s+dias?\b");
            if(pastDays.Success){
                var n=int.Parse(pastDays.Groups["n"].Value,CultureInfo.InvariantCulture);
                if(n is <1 or >365)return new(null,"Para consultas diárias, escolha de 1 a 365 dias.");
                var forward=pastDays.Groups["dir"].Value.StartsWith("prox")||pastDays.Groups["dir"].Value.StartsWith("segu");
                start=forward?today:today.AddDays(1-n);
                end=forward?today.AddDays(n-1):today;
            }
        }
        if(start is null){
            var monthSpan=Regex.Match(s,@"\b(?<dir>ultim[oa]s?|proxim[oa]s?)\s+(?<n>\d{1,2})\s+meses\b");
            if(monthSpan.Success){
                var n=int.Parse(monthSpan.Groups["n"].Value,CultureInfo.InvariantCulture);
                if(n is <1 or >60)return new(null,"Escolha um intervalo de até 60 meses.");
                var forward=monthSpan.Groups["dir"].Value.StartsWith("prox");
                start=MonthStart(today.AddMonths(forward?0:1-n));
                end=MonthEnd(today.AddMonths(forward?n-1:0));
            }
        }
        if(start is null){
            var yRange=Regex.Match(s,@"\b(?:de|entre)\s*(?<a>20\d{2})\s*(?:a|ate|e)\s*(?<b>20\d{2})\b");
            if(yRange.Success){
                var a=int.Parse(yRange.Groups["a"].Value,CultureInfo.InvariantCulture);
                var b=int.Parse(yRange.Groups["b"].Value,CultureInfo.InvariantCulture);
                if(b<a)return new(null,"Qual é o ano inicial e o ano final?");
                start=new DateTime(a,1,1);end=new DateTime(b,12,31);
            }
        }
        if(start is null){
            var trimester=Regex.Match(s,@"\b(?<n>[1-4])\s*[ºo]?\s*trimestre\b(?:\s+(?:de|do|ano)\s*(?<y>20\d{2}))?");
            var ordinal=Regex.Match(s,@"\b(?<n>primeir[oa]|segund[oa]|terceir[oa]|quart[oa])\s+trimestre\b(?:\s+(?:de|do|ano)\s*(?<y>20\d{2}))?");
            if(trimester.Success||ordinal.Success){
                var m=trimester.Success?trimester:ordinal;
                var n=trimester.Success?int.Parse(m.Groups["n"].Value,CultureInfo.InvariantCulture):
                    m.Groups["n"].Value.StartsWith("primeir")?1:
                    m.Groups["n"].Value.StartsWith("segund")?2:
                    m.Groups["n"].Value.StartsWith("terceir")?3:4;
                var yy=Year(m.Groups["y"].Value,year);
                start=new DateTime(yy,(n-1)*3+1,1);
                end=MonthEnd(start.Value.AddMonths(2));
            }
        }
        if(start is null){
            var semester=Regex.Match(s,@"\b(?:(?<n>[12])\s*[ºo]?\s*semestre|semestre\s+(?<n>[12])|(?<ord>primeir[oa]|segund[oa])\s+semestre)\b(?:\s+(?:de|do|ano)?\s*(?<y>20\d{2}))?");
            if(semester.Success){
                var yy=Year(semester.Groups["y"].Value,year);
                var n=semester.Groups["ord"].Success
                    ?semester.Groups["ord"].Value.StartsWith("primeir")?1:2
                    :int.Parse(semester.Groups["n"].Value,CultureInfo.InvariantCulture);
                start=new DateTime(yy,(n-1)*6+1,1);
                end=MonthEnd(start.Value.AddMonths(5));
            }
        }
        if(start is null){
            if(Has(s,"mes passado","mes anterior","ultimo mes")){
                start=MonthStart(today.AddMonths(-1));end=MonthEnd(start.Value);
            } else if(Has(s,"mes que vem","proximo mes","mes seguinte")){
                start=MonthStart(today.AddMonths(1));end=MonthEnd(start.Value);
            } else if(Has(s,"ano passado","ano anterior","ultimo ano")){
                start=new DateTime(year-1,1,1);end=new DateTime(year-1,12,31);
            } else if(Has(s,"ano que vem","proximo ano","ano seguinte")){
                start=new DateTime(year+1,1,1);end=new DateTime(year+1,12,31);
            } else if(Has(s,"este ano","esse ano","ano atual","neste ano","deste ano")){
                start=new DateTime(year,1,1);end=new DateTime(year,12,31);
            } else if(Has(s,"semana passada","ultima semana")){
                var monday=today.AddDays(-(((int)today.DayOfWeek+6)%7)-7);
                start=monday;end=monday.AddDays(6);
            } else if(Has(s,"esta semana","essa semana","nesta semana")){
                var monday=today.AddDays(-(((int)today.DayOfWeek+6)%7));
                start=monday;end=monday.AddDays(6);
            } else if(Has(s,"semana que vem","proxima semana")){
                var monday=today.AddDays(7-(((int)today.DayOfWeek+6)%7));
                start=monday;end=monday.AddDays(6);
            } else if(Has(s,"hoje")){start=today;end=today;
            } else if(Has(s,"amanha")){start=today.AddDays(1);end=start;
            } else if(Has(s,"ontem")){start=today.AddDays(-1);end=start;
            } else if(Has(s,"primeira quinzena")){
                start=MonthStart(today);end=start.Value.AddDays(14);
            } else if(Has(s,"segunda quinzena")){
                start=MonthStart(today).AddDays(15);end=MonthEnd(today);
            }
        }
        if(start is null && Has(s,"semestre","trimestre") &&
           !Has(s,"media por trimestre","media por semestre","por trimestre","por semestre")){
            return new(null,"Qual semestre ou trimestre deseja consultar? Informe o número e, se necessário, o ano.");
        }
        if(start is null){
            // An isolated year means January–December, never one month.
            var oneYear=Regex.Match(s,@"\b(?<y>20\d{2})\b");
            if(oneYear.Success){
                var yy=int.Parse(oneYear.Groups["y"].Value,CultureInfo.InvariantCulture);
                start=new DateTime(yy,1,1);end=new DateTime(yy,12,31);
            }
        }
        if(start.HasValue&&end.HasValue){
            if(start.Value>end.Value)return new(null,"A data inicial ficou posterior à final. Pode confirmar o período?");
            p.From=start.Value;p.To=end.Value;p.AllTime=false;p.ExplicitPeriod=true;
            return null;
        }
        if(HasTimeTokens(s) && !Has(s,"este mes","esse mes","mes atual","neste mes","deste mes","no mes",
            "desse mes","mensal","mensais","mensalmente","por mes","mes a mes","ano a ano",
            "por ano","por dia","dia a dia","media mensal","media diaria"))
            return new(null,"Não consegui identificar o período com segurança. Pode informar o mês/ano, duas datas ou o intervalo desejado?");
        if(!follow){
            p.From=MonthStart(today);p.To=MonthEnd(today);p.AllTime=false;
        }
        return null;
    }

    private static bool IsFollowUp(string s) => HasRegex(s,
        @"^(?:e\s+|agora\s+|mas\s+|dess[ae]s?\b|diss[oa]\b|so\s+|apenas\s+|somente\s+|sem\s+|exceto\s+|exclu\w*\s+|compare\s+|comparando\s+|e\s+quanto\s+|por\s+|do\s+mesmo\s+|destes\s+|destas\s+)");

    private static string? MethodFrom(string s) {
        if(Has(s,"cartao de credito","no credito","credito","credito parcelado"))return "Crédito";
        if(Has(s,"cartao de debito","debito"))return "Débito";
        if(Has(s,"pix"))return "Pix";
        if(Has(s,"boleto","boletos"))return "Boleto";
        if(Has(s,"transferencia","transferencias"))return "Transferência";
        if(Has(s,"dinheiro","especie"))return "Dinheiro";
        return null;
    }
    private static bool Excluded(string s,string target){
        var at=s.IndexOf(target,StringComparison.Ordinal);
        if(at<0)return false;
        var prefix=s.Substring(Math.Max(0,at-52),Math.Min(52,at));
        return HasRegex(prefix,@"(?:sem|exceto|menos|tirando|exclu\w*|desconsider\w*|nao considerar|retir\w*)\s+(?:[a-z]+\s+){0,6}$");
    }
    private static bool HasFinance(string s)=>Has(s,
        "despesa","despesas","gasto","gastos","gastei","conta","contas","pagar","pago","pagas",
        "pagos","pendentes","dividas","divida","credito","debito","pix","boleto",
        "vencidas","vencidos","vencer","vence","vencem","vencimento","valor",
        "receita","receitas","receber","recebimentos","recebimento","recebi","entradas",
        "entrada","lucro","prejuizo","resultado","saldo","metas","meta","parcelas","recorrencias");

    public static AtlasParsedQuery Interpret(string question,AtlasQueryState? previous,DateTime today,
        IReadOnlyCollection<string> categories,IReadOnlyCollection<string> methods,IReadOnlyCollection<string> goals){
        var q=Normalize(question);
        if(q.Length is <2 or >1000)return new(null,"Escreva uma pergunta entre 2 e 1.000 caracteres.");
        if(Has(q,"fatura bancaria","fatura fechada","fechamento da fatura","limite do cartao",
            "saldo no banco","saldo bancario","saldo em conta","extrato bancario",
            "imposto devido","quanto vou ganhar","preve com ia","rendimento futuro","orcamento previsto"))
            return new(null,"O ATLAS não possui esses dados bancários ou uma previsão externa. Posso calcular totais e comparações a partir dos lançamentos registrados.");
        if(HasRegex(q,@"\b(?:alterar|editar|apagar|deletar|excluir|pague|quite|registrar|cadastrar)\s+(?:uma|a|o|os|as|meus|minhas|meu)?\s*(?:despesa|conta|receita|lancamento|parcelas?)"))
            return new(null,"Este chat é apenas para consultas gerenciais. Use as telas de Despesas, Receitas ou Metas para alterar registros.");

        var follow=previous is not null && IsFollowUp(q);
        var p=follow?Copy(previous!):new AtlasQueryState{
            From=new DateTime(today.Year,today.Month,1),
            To=new DateTime(today.Year,today.Month,DateTime.DaysInMonth(today.Year,today.Month))
        };
        if(!follow && !HasFinance(q) && !Has(q,"extrato","historico","comparar","compare",
            "media","total","resumo","evolucao","distribuicao"))
            return new(null,"Você quer analisar despesas, receitas, resultado financeiro ou metas?");

        var expenses=Has(q,"despesa","despesas","gasto","gastos","gastei","pagar","a pagar",
            "pago","pagas","pagos","vencidas","vencidos","vencer","vence","vencem","vencimento",
            "conta","contas","divida","dividas","parcelas","parcelamentos");
        var revenues=Has(q,"receita","receitas","receber","recebimento","recebimentos","recebi",
            "entrada","entradas","ganhos","ganhei","faturamento");
        var goalsMentioned=Has(q,"meta","metas","objetivos","objetivo");
        var resultMentioned=Has(q,"resultado","lucro","prejuizo","superavit","deficit",
            "diferenca entre receitas e despesas","receitas menos despesas","balanco","saldo financeiro");
        if(Has(q,"cartao") && !Has(q,"credito","debito") && !follow)
            return new(null,"Você quer consultar os lançamentos de cartão de crédito ou débito?");
        if(goalsMentioned) p.Kind="goals";
        else if(resultMentioned || (expenses&&revenues))p.Kind="result";
        else if(expenses)p.Kind="expense";
        else if(revenues)p.Kind="revenue";
        else if(!follow && MethodFrom(q)!=null)p.Kind="expense";
        else if(!follow && Has(q,"extrato","historico","panorama"))p.Kind="expense";
        else if(!follow && !goalsMentioned && !expenses && !revenues)
            return new(null,"Você quer consultar despesas, receitas, resultado financeiro ou metas?");

        var parsedPeriod=ParsePeriod(q,today,p,follow);
        if(parsedPeriod is not null)return parsedPeriod;
        if(p.From.Year<2000||p.To.Year>2100||p.From>p.To)
            return new(null,"Informe um período entre os anos de 2000 e 2100.");

        if(p.Kind=="goals") {
            var matched=goals.OrderByDescending(x=>x.Length).FirstOrDefault(x=>Has(q,Normalize(x)));
            if(matched is not null)p.GoalName=matched;
            p.GroupBy=Has(q,"por mes","mes a mes","todos os meses")?"month":
                Has(q,"por ano","ano a ano")?"year":"none";
            p.Status=Has(q,"concluidas","alcancadas","atingidas")?"completed":
                Has(q,"pendentes","nao alcancadas","a cumprir")?"pending":"all";
            p.DateField="date";p.Metric="total";return new(p);
        }
        if(p.Kind=="result"){
            p.DateField="date";p.Status="all";p.GroupBy=Has(q,"mes a mes","por mes",
                "mensalmente","todos os meses")?"month":Has(q,"ano a ano","por ano")?"year":p.GroupBy;
        } else if(p.Kind=="expense"){
            if(Has(q,"a pagar","tenho para pagar","tenho que pagar","preciso pagar","devo pagar",
                "vencer","vence","vencem","vencimento","vencimentos","vencidas","atrasadas")){
                p.DateField="due";p.Status="pending";
            }
            if(Has(q,"a vencer","vencimentos futuros","proximos vencimentos")){p.DateField="due";p.Status="pending";}
            if(Has(q,"pagas","pagos","ja pagos","quitadas","quitados","paguei",
                "ja paguei"))p.Status="completed";
            if(Has(q,"pendente","pendentes","aberto","em aberto","nao pagas","nao pagos",
                "sem pagar"))p.Status="pending";
            if(Has(q,"todas as situacoes","pagas e pendentes","independente do status"))p.Status="all";
            if(Has(q,"vencidas","atrasadas","atrasados","em atraso")){
                p.DateField="due";p.Status="pending";p.Overdue=true;
                if(!HasTimeTokens(q)){
                    p.AllTime=true;p.From=new DateTime(2000,1,1);p.To=today.AddDays(-1);
                }
            }else if(Has(q,"a vencer","nao vencidas"))p.Overdue=false;
            if(Has(q,"parcelas","parcelado","parceladas","parcelamento"))p.Obligation="installment";
            if(Has(q,"recorrentes","recorrente","recorrencias","recorrencia"))p.Obligation="recurring";
            if(Has(q,"todas as despesas","todos os lancamentos") && !follow)p.Obligation=null;
        } else if(p.Kind=="revenue"){
            if(Has(q,"a receber","previsao de recebimento","previsto para receber",
                "recebimentos previstos","receita prevista")){p.DateField="expected";p.Status="pending";}
            if(Has(q,"recebidas","recebidos","ja recebi","recebi"))p.Status="completed";
            if(Has(q,"pendentes","nao recebidas","a receber"))p.Status="pending";
            if(Has(q,"todas as situacoes","recebidas e pendentes"))p.Status="all";
            if(Has(q,"no dia que recebi","data de recebimento","quando recebi")){
                p.DateField="received";p.Status="completed";
            }
            if(Has(q,"recorrentes","recorrente","recorrencias"))p.Obligation="recurring";
        }
        if(Has(q,"quando paguei","no dia em que paguei","data em que paguei","data de pagamento"))
            return new(null,"As despesas do ATLAS registram se foram pagas, mas não a data efetiva do pagamento. Posso calcular valores pagos pela competência ou vencimento.");
        if(p.Kind=="expense" && Has(q,"por recebimento","data que recebi"))
            return new(null,"Despesas não possuem data de recebimento. Quer usar a competência ou o vencimento?");
        if(p.Kind=="result" && Has(q,"pago e recebido","caixa realizado","saldo de caixa"))
            return new(null,"O ATLAS não registra a data efetiva do pagamento das despesas. Posso calcular o resultado por competência ou os totais marcados como pagos/recebidos.");

        var isFixed=Has(q,"fixa","fixas","fixo","fixos");
        var variable=Has(q,"variavel","variaveis");
        if(p.Kind=="expense"){
            if(isFixed&&variable)p.ExpenseTypes=["Fixa","Variável"];
            else if(isFixed)p.ExpenseTypes=["Fixa"];
            else if(variable)p.ExpenseTypes=["Variável"];
            if(Has(q,"sem tipo","qualquer tipo"))p.ExpenseTypes=[];
        }
        if(p.Kind=="result" && (isFixed||variable))
            return new(null,"O resultado financeiro compara todas as receitas e despesas. Para filtrar despesas fixas ou variáveis, consulte apenas as despesas.");

        var knownMethods=methods.Concat(["Pix","Dinheiro","Débito","Crédito","Transferência","Boleto"])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var inputMethods=knownMethods.Where(m=>Has(q,Normalize(m))).ToList();
        var pm=MethodFrom(q);
        if(pm!=null && !inputMethods.Contains(pm))inputMethods.Add(pm);
        if(inputMethods.Count>0 && p.Kind is "expense" or "revenue"){
            // A new standalone question starts without any inherited filters.
            if(!follow){p.IncludeMethods.Clear();p.ExcludeMethods.Clear();}
            foreach(var m in inputMethods){
                p.IncludeMethods.RemoveAll(x=>x==m);p.ExcludeMethods.RemoveAll(x=>x==m);
                if(Excluded(q,Normalize(m)))p.ExcludeMethods.Add(m);
                else p.IncludeMethods.Add(m);
            }
        }
        if(p.Kind=="expense"){
            var hits=categories.Where(x=>!string.IsNullOrWhiteSpace(x) && Normalize(x).Length>=3 &&
                Has(q,Normalize(x))).OrderByDescending(x=>x.Length).ToList();
            if(hits.Count>0){
                if(!follow){p.IncludeCategories.Clear();p.ExcludeCategories.Clear();}
                foreach(var c in hits){
                    p.IncludeCategories.RemoveAll(x=>x==c);p.ExcludeCategories.RemoveAll(x=>x==c);
                    if(Excluded(q,Normalize(c)))p.ExcludeCategories.Add(c);
                    else p.IncludeCategories.Add(c);
                }
            }
        }
        if(Has(q,"sem categorias","qualquer categoria")){p.IncludeCategories=[];p.ExcludeCategories=[];}
        if(Has(q,"sem forma de pagamento","qualquer forma de pagamento")){
            p.IncludeMethods=[];p.ExcludeMethods=[];
        }
        var description=Regex.Match(question,@"\b(?:descricao|descrição|referente a|com o nome)\s*(?:contem|contém|de|a)?\s*[""']?([\p{L}\p{N}][\p{L}\p{N} ._-]{1,60})",
            RegexOptions.IgnoreCase);
        if(description.Success) p.Search=description.Groups[1].Value.Trim().Trim('"','\'');
        if(Has(q,"limpar busca","qualquer descricao"))p.Search="";
        if(p.Kind is "result" && (p.IncludeMethods.Count>0||p.IncludeCategories.Count>0||
            p.ExcludeCategories.Count>0||p.ExpenseTypes.Count>0))
            return new(null,"Para comparar receitas e despesas, use primeiro o resultado geral. Filtros específicos por categoria ou pagamento são feitos nas consultas de despesas ou receitas.");

        // Grouping belongs to the executive response, never itemized ledger output.
        if(Has(q,"todos os meses","mes a mes","por mes","mensalmente","meses do ano",
            "evolucao mensal","historico mensal","extrato mensal"))
            p.GroupBy="month";
        else if(Has(q,"ano a ano","por ano","evolucao anual","historico anual"))
            p.GroupBy="year";
        else if(Has(q,"por dia","dia a dia","diariamente"))p.GroupBy="day";
        else if(Has(q,"por categoria","categorias","distribuicao por categoria"))p.GroupBy="category";
        else if(Has(q,"por forma de pagamento","por meio de pagamento","por metodo de pagamento",
            "por pagamento","formas de pagamento"))p.GroupBy="method";
        else if(Has(q,"fixas e variaveis","fixas versus variaveis","fixas vs variaveis","por tipo",
            "tipo de despesa"))p.GroupBy="type";
        else if(Has(q,"por status","por situacao"))p.GroupBy="status";
        if(Has(q,"total geral","sem agrupamento","apenas o total","so o total"))p.GroupBy="none";

        // Asking for an extrato in the chat means a MONTHLY SUMMARY, not individual entries.
        if(Has(q,"extrato","historico completo","panorama","evolucao") && p.GroupBy=="none"){
            p.GroupBy=p.AllTime?"month":"month";
        }
        if(p.Kind=="revenue"&&p.GroupBy=="category")
            return new(null,"Receitas não possuem categorias de despesas. Posso agrupar por mês, forma de pagamento ou situação.");

        if(Has(q,"quantas","quantos","numero de","quantidade de"))p.Metric="count";
        else if(Has(q,"media mensal","media por mes","media diaria","media por dia","media",
            "ticket medio"))p.Metric="average";
        else if(Has(q,"maior","maximo","maiores","mais caro","mais alta","mais altas",
            "categoria que mais"))p.Metric="largest";
        else if(Has(q,"menor","minimo","menores","mais barato","mais baixa"))p.Metric="smallest";
        else if(Has(q,"percentual","porcentagem","representa do total","participacao"))p.Metric="share";
        else if(!follow)p.Metric="total";

        var compareType=p.Kind=="expense" && isFixed && variable;
        var comparison=!compareType && Has(q,"compare","compara","comparar","comparacao","versus","vs","evoluiu",
            "variacao","cresceu","crescimento","reduziu","diferenca para","diferenca entre");
        if(comparison){
            p.Compare=true;
            if(p.CompareFrom.HasValue && p.CompareTo.HasValue)
                return new(p);
            var baseline=Regex.Match(q,@"\b(?:com|versus|vs|em relacao a|comparado a)\s+(?<y>20\d{2})\b");
            var explicitBaseline=baseline.Success?int.Parse(baseline.Groups["y"].Value,CultureInfo.InvariantCulture):0;
            var before=Regex.Match(q,@"\b(?:com|versus|vs|em relacao a)\s+(?:o\s+)?(?<period>mes passado|mes anterior|ano passado|ano anterior)\b");
            if(explicitBaseline>0){
                p.CompareFrom=new DateTime(explicitBaseline,1,1);
                p.CompareTo=new DateTime(explicitBaseline,12,31);
            } else if(before.Success){
                var pastYear=before.Groups["period"].Value.Contains("ano");
                p.CompareFrom=pastYear?new DateTime(today.Year-1,1,1):
                    new DateTime(today.AddMonths(-1).Year,today.AddMonths(-1).Month,1);
                p.CompareTo=pastYear?new DateTime(today.Year-1,12,31):
                    p.CompareFrom.Value.AddMonths(1).AddDays(-1);
            } else {
                if(p.AllTime)return new(null,"Para comparar o histórico completo, informe os dois períodos desejados.");
                var length=(p.To-p.From).Days+1;
                if(p.From.Day==1 && p.To.Day==DateTime.DaysInMonth(p.To.Year,p.To.Month)){
                    var n=(p.To.Year-p.From.Year)*12+p.To.Month-p.From.Month+1;
                    p.CompareFrom=p.From.AddMonths(-n);
                    p.CompareTo=p.From.AddDays(-1);
                } else {
                    p.CompareFrom=p.From.AddDays(-length);
                    p.CompareTo=p.From.AddDays(-1);
                }
            }
        } else if(!follow){p.Compare=false;p.CompareFrom=null;p.CompareTo=null;}

        if(p.Kind=="result"){
            p.Status="all";p.DateField="date";
            p.IncludeCategories=[];p.ExcludeCategories=[];p.IncludeMethods=[];p.ExcludeMethods=[];
            p.ExpenseTypes=[];p.Obligation=null;
        }
        if(p.Kind=="expense"&&p.GroupBy=="type"&&p.ExpenseTypes.Count==2)p.ExpenseTypes=[];
        if(p.Kind=="goals")p.GroupBy="none";
        if(p.Kind is not ("expense" or "revenue" or "result" or "goals") ||
           p.Status is not ("all" or "pending" or "completed") ||
           p.DateField is not ("date" or "due" or "expected" or "received") ||
           p.GroupBy is not ("none" or "month" or "year" or "day" or "category" or "method" or "type" or "status") ||
           p.Metric is not ("total" or "count" or "average" or "largest" or "smallest" or "share") ||
           p.IncludeCategories.Count>40||p.ExcludeCategories.Count>40||
           p.IncludeMethods.Count>12||p.ExcludeMethods.Count>12||
           p.Search.Length>100)
            return new(null,"Não consegui validar todos os critérios. Pode reformular sua consulta?");
        return new(p);
    }
    private static AtlasQueryState Copy(AtlasQueryState x)=>new(){
        Kind=x.Kind,DateField=x.DateField,From=x.From,To=x.To,AllTime=x.AllTime,
        ExplicitPeriod=x.ExplicitPeriod,
        Status=x.Status,GroupBy=x.GroupBy,Metric=x.Metric,Compare=x.Compare,
        CompareFrom=x.CompareFrom,CompareTo=x.CompareTo,Overdue=x.Overdue,
        Obligation=x.Obligation,GoalName=x.GoalName,Search=x.Search,
        IncludeCategories=[..x.IncludeCategories],ExcludeCategories=[..x.ExcludeCategories],
        IncludeMethods=[..x.IncludeMethods],ExcludeMethods=[..x.ExcludeMethods],
        ExpenseTypes=[..x.ExpenseTypes]
    };
}
