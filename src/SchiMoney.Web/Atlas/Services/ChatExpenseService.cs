using System.Globalization;
using System.Text.RegularExpressions;
using Atlas.Controllers;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Atlas.Services;

// Separate write workflow: never invoked from existing financial-query endpoint.
public sealed class ChatExpenseService(
    FinanceDbContext db, CurrentUser user, AuditService audit,
    RecurringService recurrence, IDataProtectionProvider protection,
    ILogger<ChatExpenseService> logger)
{
    private static readonly CultureInfo Br=CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] Methods=["Pix","Dinheiro","Débito","Crédito","Transferência","Boleto"];
    // Local compiled vocabulary: no runtime file or manifest dependency.
    private static readonly Dictionary<string,string[]> ExpenseAliases = new(StringComparer.Ordinal) {
        ["create"]=new string[]{"registrar","registre","registra","cadastrar","cadastre","cadastra","lançar","lance","lança","adicionar","adicione","adiciona","incluir","inclua","inclui","anotar","anote","anota","comprei","gastei","paguei","quitei","desembolsei","adquiri","contratei","abasteci","almocei","jantei","peguei um uber","tive uma despesa","tive um gasto","vou pagar","tenho que pagar","preciso pagar","ficou para pagar"},
        ["query"]=new string[]{"quanto","qual","quais","liste","mostre","extrato","histórico","total","saldo","comparar"},
        ["existingPayment"]=new string[]{"paguei aquela conta","quitei a despesa cadastrada","dar baixa","marcar como paga","paguei a parcela que estava pendente"},
        ["nonCreate"]=new string[]{"não registre","não lance","só simulando","por exemplo","quanto eu paguei","se eu comprar","estou pensando em comprar"},
        ["ambiguousMethod"]=new string[]{"cartão","à vista","conta","transferi","qr code","parcelado","fiado","crediário"},
        ["fixed"]=new string[]{"fixa","fixo","fixas","fixos","despesa fixa","custo fixo","gasto fixo","valor fixo mensal"},
        ["variable"]=new string[]{"variável","variavel","variáveis","variaveis","despesa variável","gasto variável","valor varia"},
        ["recurring"]=new string[]{"todo mês","todos os meses","cada mês","mensalmente","mensal","recorrente","recorrência","mês a mês","uma vez por mês","a cada mês","repetir todo mês","repetir mensalmente","mensalidade","assinatura mensal"},
        ["nonRecurring"]=new string[]{"não é recorrente","não repetir","não repete","só este mês","somente este mês","uma única vez","avulsa","pontual","não é mensal"},
        ["unsupportedRecurrence"]=new string[]{"semanal","quinzenal","anual","trimestral","semestral","todo dia","diariamente","a cada dois meses","a cada 15 dias","todo ano"},
        ["paid"]=new string[]{"paguei","quitei","já paguei","já está paga","já está pago","já paga","já pago","foi paga","foi pago","quitada","quitado","liquidei","pagamento realizado","pagamento efetuado","já saiu da conta"},
        ["pastPurchase"]=new string[]{"comprei","gastei","adquiri","desembolsei","abasteci","almocei","jantei","contratei"},
        ["pending"]=new string[]{"não paguei","ainda não paguei","não está paga","não está pago","a pagar","em aberto","pendente","não quitada","vou pagar","pagarei","pagar depois","ficou para pagar","a prazo","fiado","pagamento agendado","pix agendado","ainda vou pagar"},
        ["installment"]=new string[]{"parcelas","vezes","x","parcelado em","dividido em","prestação","prestações","cada parcela","por parcela","valor total","no total","cada prestação"},
        ["date"]=new string[]{"hoje","ontem","anteontem","amanhã","depois de amanhã","há dois dias","há três dias","dia","em","no dia","data da compra","referência","competência","vence","vencimento","vencerá","pagar até","primeiro boleto","primeira parcela"},
        ["ambiguousCategory"]=new string[]{"mercado","supermercado","farmácia","posto","amazon","mercado livre","shopee","assinatura","manutenção","seguro","mensalidade","taxa","internet","água","condomínio","material","serviço","compra","conta","presente","app","plano"}
    };
    private static readonly Dictionary<string,string[]> ExpenseCategories = new(StringComparer.Ordinal) {
        ["Alimentação"]=new string[]{"chocolate","bombom","trufa","doce","salgado","cafezinho","café","lanche","almoço","jantar","café da manhã","restaurante","lanchonete","padaria","pizza","hambúrguer","marmita","refeição","ifood","delivery de comida","pão","leite","carne","fruta","verdura","arroz","feijão","biscoito","sorvete","açaí","suco","refrigerante","comida","alimento","hortifruti","açougue"},
        ["Aluguel"]=new string[]{"aluguel","locação de imóvel","aluguel da casa","aluguel do apartamento","aluguel do escritório","aluguel do galpão"},
        ["Compras"]=new string[]{"tênis","sapato","roupa","camiseta","calça","vestido","casaco","celular","smartphone","televisão","geladeira","fogão","microondas","máquina de lavar","sofá","móvel","perfume","brinquedo","livro","relógio","óculos","eletrodoméstico","eletrônico","calçado","mochila"},
        ["Contabilidade"]=new string[]{"contador","contadora","honorários contábeis","escritório contábil","serviço contábil","mensalidade contábil","contabilidade"},
        ["Energia"]=new string[]{"conta de luz","energia elétrica","fatura de energia","eletricidade","celesc","cemig","copel","enel","eletropaulo"},
        ["Impostos"]=new string[]{"imposto","tributo","ipva","iptu","iss","icms","das mei","darf","simples nacional","taxa de licenciamento","irpf","irpj","inss"},
        ["Infraestrutura"]=new string[]{"reforma","obra","instalação elétrica","instalação hidráulica","manutenção predial","reparo estrutural","infraestrutura","servidor físico","cabeamento","rede de computadores"},
        ["Marketing"]=new string[]{"tráfego pago","anúncio","campanha publicitária","meta ads","facebook ads","google ads","publicidade","panfleto","impulsionamento","marketing","gestão de tráfego"},
        ["Material"]=new string[]{"material de escritório","papel sulfite","caneta","cartucho de tinta","toner","material escolar","material de limpeza","embalagem","insumo","material de construção","cimento","parafuso","ferramenta"},
        ["Serviços"]=new string[]{"mão de obra","prestador de serviço","consultoria","honorários jurídicos","advogado","serviço de limpeza","lavanderia","corte de cabelo","barbearia","cabeleireiro","conserto","assistência técnica","serviço de internet","plano de internet","telefonia","freelancer"},
        ["Software"]=new string[]{"licença de software","assinatura de software","saas","chatgpt","openai","microsoft 365","office 365","antivírus","domínio de site","hospedagem de site","software","licença digital","api paga","github copilot"},
        ["Transporte"]=new string[]{"gasolina","diesel","etanol","combustível","abastecimento","uber","99 corrida","táxi","ônibus","passagem de ônibus","passagem aérea","metrô","pedágio","estacionamento","frete","transporte","corrida de aplicativo"},
        ["Outros"]=new string[]{}
    };
    private static readonly Dictionary<string,string[]> ExpenseMethods = new(StringComparer.Ordinal) {
        ["Pix"]=new string[]{"pix","piks","píx","via pix","chave pix","qr code pix"},
        ["Dinheiro"]=new string[]{"dinheiro","em espécie","em cash","notas em dinheiro"},
        ["Débito"]=new string[]{"débito","debito","cartão de débito","no débito"},
        ["Crédito"]=new string[]{"crédito","credito","cartão de crédito","no crédito","cartão parcelado"},
        ["Transferência"]=new string[]{"transferência","transferencia","ted","doc bancário","transferência bancária"},
        ["Boleto"]=new string[]{"boleto","boleto bancário","boletos","código de barras do boleto"}
    };
    private static bool Known(string text,string group) => ExpenseAliases.TryGetValue(group,out var terms) &&
        terms.Any(x=>AtlasMacroParser.Has(text,AtlasMacroParser.Normalize(x)));
    private static string[] Matches(string text,string group) => (group=="categories"?ExpenseCategories:ExpenseMethods)
        .Where(p=>p.Value.Any(x=>AtlasMacroParser.Has(text,AtlasMacroParser.Normalize(x))))
        .Select(p=>p.Key).ToArray();
    private readonly IDataProtector protector=protection.CreateProtector("ATLAS.ChatExpense.Intent.v1");

    public sealed class Draft {
        public string IntentToken { get; set; }="";
        public string Description { get; set; }="";
        public string Category { get; set; }="";
        public string ExpenseType { get; set; }="";
        public string PaymentMethod { get; set; }="";
        public decimal? Amount { get; set; }
        public string AmountBasis { get; set; }="total"; // total or installment
        public int Installments { get; set; }=1;
        public bool IsRecurring { get; set; }
        public bool Paid { get; set; }
        public DateTime? ReferenceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public DateTime? FirstBillDate { get; set; }
        public bool ConfirmHistoricalRecurrence { get; set; }
        public string? Notes { get; set; }
    }

    private sealed record Intent(string UserId,Guid Nonce,DateTime IssuedUtc);
    private static DateTime Today()=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).Date;

    // Deliberately matches only explicit requests to record expenditure. Questions keep
    // using Intelligence/Ask unchanged, even if they contain words such as "paguei".
    public static bool IsCreateIntent(string input){
        var s=AtlasMacroParser.Normalize(input);
        if(s.EndsWith("?")||Known(s,"nonCreate")||Known(s,"existingPayment")||
            Regex.IsMatch(s,@"\b(?:nao comprei|nao gastei|nao registre|nao lance|se eu|quanto|qual foi|quais|simular|hipoteticamente)\b"))return false;
        var prefix=Regex.Replace(s,@"^(?:(?:atlas|por favor|pode|poderia|favor|eu|hoje|ontem|anteontem|amanha|agora|acabei de|quero|preciso|vou)\s*[,!]?\s+){0,6}","");
        return ExpenseAliases["create"]
            .Select(AtlasMacroParser.Normalize)
            .Any(x=>Regex.IsMatch(prefix,@"^"+Regex.Escape(x)+@"(?![a-z0-9])")) ||
            Regex.IsMatch(s,@"^(?:eu\s+)?(?:vou comprar|vou gastar|vou pagar|pagarei|comprarei|gastarei|estou pagando|acabei de pagar|acabei de comprar|tenho uma despesa|tenho uma conta|gasto|pago)\b");

    }

    private static string? DetectMethod(string normalized){
        if(AtlasMacroParser.Has(normalized,"cartao de credito","no credito","credito"))return "Crédito";
        if(AtlasMacroParser.Has(normalized,"cartao de debito","debito"))return "Débito";
        if(AtlasMacroParser.Has(normalized,"pix"))return "Pix";
        if(AtlasMacroParser.Has(normalized,"boleto","boletos"))return "Boleto";
        if(AtlasMacroParser.Has(normalized,"transferencia","transferencias"))return "Transferência";
        if(AtlasMacroParser.Has(normalized,"dinheiro","em especie"))return "Dinheiro";
        return null;
    }
    private static DateTime? DateFromText(string text){
        var match=Regex.Match(text,@"(?<!\d)(?<d>[0-3]?\d)[/.-](?<m>[01]?\d)[/.-](?<y>20\d{2}|\d{2})(?!\d)");
        if(!match.Success)return null;
        var day=int.Parse(match.Groups["d"].Value,CultureInfo.InvariantCulture);
        var month=int.Parse(match.Groups["m"].Value,CultureInfo.InvariantCulture);
        var year=int.Parse(match.Groups["y"].Value,CultureInfo.InvariantCulture);
        if(year<100)year+=2000;
        if(year is <2000 or >2100||month is <1 or >12||
            day<1||day>DateTime.DaysInMonth(year,month))return null;
        return new DateTime(year,month,day);
    }
    private static DateTime? NamedDate(string text, DateTime today){
        var match=Regex.Match(AtlasMacroParser.Normalize(text),
            @"\b(?:dia\s+)?(?<d>[0-3]?\d)\s+de\s+(?<m>janeiro|fevereiro|marco|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro)(?:\s+(?:de\s+)?(?<y>20\d{2}))?");
        if(!match.Success)return null;
        var names=new[]{"janeiro","fevereiro","marco","abril","maio","junho","julho","agosto","setembro","outubro","novembro","dezembro"};
        var month=Array.IndexOf(names,match.Groups["m"].Value)+1;
        var year=match.Groups["y"].Success?int.Parse(match.Groups["y"].Value,CultureInfo.InvariantCulture):today.Year;
        var day=int.Parse(match.Groups["d"].Value,CultureInfo.InvariantCulture);
        return day is >0 and <=31 && day<=DateTime.DaysInMonth(year,month)
            ?new DateTime(year,month,day):null;
    }
    private static bool TryMoney(string input,out decimal amount,out string snippet) {
        amount=0;snippet="";
        if(Regex.IsMatch(input,@"(?i)R\$\s*-|\b(?:valor\s+de|por|gastei|paguei)\s*-\d"))return false;
        var m=Regex.Match(input,@"(?i)R\$\s*(?<value>\d[\d.,]*)|(?<value>\d[\d.,]*)\s*reais\b");
        if(!m.Success)m=Regex.Match(input,@"(?i)\b(?:valor\s+de|por|custou|gastei|paguei|de)\s+(?<value>\d[\d.,]*)(?![\d/.-])\b(?!\s*(?:x\b|vezes\b|parcelas\b|dias\b|meses\b|de\s+(?:janeiro|fevereiro|mar[cç]o|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro)))");

        if(!m.Success)return false;
        var v=m.Groups["value"].Value.TrimEnd('.',',');
        if(string.IsNullOrWhiteSpace(v))return false;
        // Brazilian notation: comma is decimal, dot with 3-digit groups is thousands.
        if(v.Contains(',')){
            v=v.Replace(".","");
            if(v.Count(c=>c==',')!=1)return false;
            v=v.Replace(',','.');
        }else if(v.Contains('.')){
            if(Regex.IsMatch(v,@"^\d{1,3}(?:\.\d{3})+$"))v=v.Replace(".","");
            else if(v.Count(c=>c=='.')!=1)return false;
        }
        if(!decimal.TryParse(v,NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out amount)||
            amount<=0||amount>999999999999.99m||
            decimal.Round(amount,2)!=amount)return false;
        snippet=m.Value;return true;
    }

    public async Task<object> PrepareAsync(string text,CancellationToken ct){
        if(!IsCreateIntent(text))return new { error="Descreva o registro usando, por exemplo, 'registrar despesa de R$ 85'." };
        var normalized=AtlasMacroParser.Normalize(text);
        var today=Today();
        if(Known(normalized,"nonCreate") || Known(normalized,"existingPayment"))
            return new {error="Essa mensagem não deve criar uma nova despesa. Se já estiver cadastrada, use a baixa existente em Despesas."};
        if(Known(normalized,"unsupportedRecurrence") && !Regex.IsMatch(normalized,@"\btodo dia\s+\d{1,2}\b"))
            return new {error="O ATLAS aceita recorrência mensal. Informe se deseja uma despesa avulsa ou mensal."};
        if(Regex.IsMatch(normalized,@"\b(?:usd|eur|dolares|euros|metade|pagamento parcial)\b|us\$"))
            return new {error="Informe um valor integral em reais para uma nova despesa; pagamentos parciais precisam ser tratados separadamente."};
        var draft=new Draft { ReferenceDate=today };
        var categories=ExpensesController.DefaultCategories.Concat(
            await db.Expenses.AsNoTracking().Where(x=>x.UserId==user.Id)
                .Select(x=>x.Category).Distinct().Take(100).ToListAsync(ct))
            .Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct()
            .OrderBy(x=>x,StringComparer.Create(Br,false)).ToList();

        var amountMatch=TryMoney(text,out var value,out var snippet);
        if(amountMatch)draft.Amount=value;
        else {
            var bare=Regex.Match(text,@"(?i)\b(?:gastei|paguei|por|valor\s+de)\s+(?<n>\d+(?:[.,]\d{1,2})?)(?![\d/.-])");
            if(bare.Success && TryMoney("R$ "+bare.Groups["n"].Value,out value,out _)){
                draft.Amount=value;snippet=bare.Value;
            }
        }
        var explicitAmounts=Regex.Matches(text,@"(?i)R\$\s*\d[\d.,]*");
        if(Regex.IsMatch(normalized,@"\b(?:ja cadastrada|ja cadastrado|ja registrada|ja registrado|que estava pendente|que estava em aberto|aquela despesa|aquela conta)\b") && Known(normalized,"paid"))
            return new {error="Se a despesa já existe, faça a baixa em Despesas para evitar duplicidade."};
        if(explicitAmounts.Count>1)
            return new {error="Encontrei mais de um valor. Informe uma despesa por vez, ou esclareça o total e o valor de cada parcela."};
        draft.Installments=ExpenseInstallmentRules.DetectQuantity(normalized);
        if(draft.Installments<0)
            return new {error="A quantidade de parcelas precisa estar entre 1 e 120. Informe novamente a despesa."};
        // Bind a per-installment amount to the actual amount next to its qualifier.
        // Never multiply an already stated total by the installment count.
        var perAmount=Regex.Match(normalized,
            @"\b(?:\d{1,3}\s*x\s*(?:de\s+)?|(?:parcela|parcelas|prestacao|prestacoes|pix|pagamentos|vezes)\s+de\s+)(?:r\$\s*)?(?<value>\d[\d.,]*)");
        draft.AmountBasis="total";
        if(draft.Installments!=1 && perAmount.Success){
            if(TryMoney(normalized[..perAmount.Index],out _,out _))
                return new {error="Informe apenas o valor total ou o valor de cada parcela, para evitar duplicidade de valores."};
            if(TryMoney("R$ "+perAmount.Groups["value"].Value,out var perValue,out _)){
                draft.Amount=perValue;
                draft.AmountBasis="installment";
            }else draft.Amount=null;
        }
        draft.IsRecurring=!Known(normalized,"nonRecurring") && (Known(normalized,"recurring") ||
            Regex.IsMatch(normalized,@"\btodo dia\s+\d{1,2}\b"));
        var methods=Matches(normalized,"methods");
        draft.PaymentMethod=methods.Length==1?methods[0]:"";
        draft.ExpenseType=Known(normalized,"fixed")&&!Known(normalized,"variable")?"Fixa":"Variável";
        var pending=Known(normalized,"pending") || Regex.IsMatch(normalized,@"\b(?:vou comprar|comprarei|vou gastar|gastarei|ainda vou|nao comprei|tenho que pagar|preciso pagar|tenho uma conta|tenho uma despesa)\b");
        var paidExplicit=Known(normalized,"paid");
        var past=Known(normalized,"pastPurchase") || Regex.IsMatch(normalized,@"\b(?:acabei de comprar|acabei de pagar|acabei de gastar|estou pagando|pago agora)\b");
        var immediate=draft.PaymentMethod is "Pix" or "Dinheiro" or "Débito" or "Transferência";
        draft.Paid=!pending && (paidExplicit || (past && immediate));
        if(draft.PaymentMethod is "Crédito" or "Boleto")draft.Paid=false;
        var paymentKnown=pending || paidExplicit || (past && immediate) || draft.PaymentMethod is "Crédito" or "Boleto";
        // A purchase is not proof of payment of a split obligation. Ask specifically
        // about the first installment for ordinary payment methods.
        if(draft.Installments!=1 && draft.PaymentMethod is not ("Crédito" or "Boleto")){
            draft.Paid=false;
            paymentKnown=pending;
        }
        var category=categories.OrderByDescending(c=>c.Length).FirstOrDefault(c=>
            AtlasMacroParser.Has(normalized,AtlasMacroParser.Normalize(c)));
        if(category is not null)draft.Category=category;
        else {
            var suggestions=Matches(normalized,"categories").Where(categories.Contains).ToArray();
            if(suggestions.Length==1 && !Known(normalized,"ambiguousCategory"))draft.Category=suggestions[0];
        }
        var dueText=Regex.Match(normalized,
            @"\b(?:vence|vencimento|vencera|pagar ate|vence no dia)\s*(?:em|no|na|dia|de|do|o|a)?\s*(?<date>\d{1,2}[/.-]\d{1,2}(?:[/.-]\d{2,4})?|\d{1,2}\s+de\s+[a-z]+\s*(?:de\s+\d{4})?|\d{1,2})");
        if(dueText.Success){
            var due=DateFromText(dueText.Groups["date"].Value)??NamedDate(dueText.Groups["date"].Value,today);
            if(!due.HasValue && int.TryParse(dueText.Groups["date"].Value,out var dueDay) && dueDay is >=1 and <=31){
                var basis=today;
                var m=new DateTime(basis.Year,basis.Month,1);
                if(dueDay> DateTime.DaysInMonth(m.Year,m.Month))dueDay=DateTime.DaysInMonth(m.Year,m.Month);
                due=m.AddDays(dueDay-1);
                if(due.Value<today)due=RecurringService.OccurrenceDate(due.Value,m.AddMonths(1));
            }
            draft.DueDate=due;
        }
        var relativeDue=Regex.Match(normalized,@"\b(?:vence|vencimento|vencera|pagar ate|vou pagar|pagarei)\b.*?\b(?<when>depois de amanha|amanha|hoje|anteontem|ontem)\b");
        if(relativeDue.Success)draft.DueDate=today.AddDays(relativeDue.Groups["when"].Value switch {
            "depois de amanha"=>2,"amanha"=>1,"anteontem"=>-2,"ontem"=>-1,_=>0});
        if(!draft.DueDate.HasValue && dueText.Success){
            var shortDate=Regex.Match(dueText.Groups["date"].Value,@"^(?<d>\d{1,2})[/.-](?<m>\d{1,2})$");
            if(shortDate.Success)draft.DueDate=DateFromText(shortDate.Value+"/"+today.Year);
        }
        if(!draft.DueDate.HasValue && draft.IsRecurring){
            var monthly=Regex.Match(normalized,@"\btodo dia\s+(?<d>\d{1,2})\b");
            if(monthly.Success && int.TryParse(monthly.Groups["d"].Value,out var day) && day>=1&&day<=31){
                var month=new DateTime(today.Year,today.Month,1);
                draft.DueDate=month.AddDays(Math.Min(day,DateTime.DaysInMonth(month.Year,month.Month))-1);
                if(draft.DueDate<today){month=month.AddMonths(1);draft.DueDate=month.AddDays(Math.Min(day,DateTime.DaysInMonth(month.Year,month.Month))-1);}
            }
        }
        if(draft.PaymentMethod=="Boleto")draft.FirstBillDate=draft.DueDate;
        // Explicit reference/transaction date only. Due dates are distinct from competence.
        var referenceDate=Regex.Match(normalized,@"\b(?:comprei|gastei|paguei|registrei|lancamento|compra|referencia)\s+(?:em|no dia|dia)\s+(?<date>\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4})");
        var dateFromReference=referenceDate.Success?DateFromText(referenceDate.Groups["date"].Value):null;
        var referencePart=Regex.Split(normalized,@"\b(?:vence|vencimento|vencera|pagar ate)\b")[0];
        if(!dateFromReference.HasValue && !relativeDue.Success)
            dateFromReference=DateFromText(referencePart)??NamedDate(referencePart,today);
        var invalidReference=!dateFromReference.HasValue && !relativeDue.Success &&
            Regex.IsMatch(referencePart,@"(?<!\d)\d{1,2}/\d{1,2}/\d{2,4}(?!\d)");
        if(invalidReference)draft.ReferenceDate=null;
        if(dateFromReference.HasValue)draft.ReferenceDate=dateFromReference;
        else if(!relativeDue.Success){
            if(AtlasMacroParser.Has(normalized,"anteontem"))draft.ReferenceDate=today.AddDays(-2);
            else if(AtlasMacroParser.Has(normalized,"ontem"))draft.ReferenceDate=today.AddDays(-1);
            else if(AtlasMacroParser.Has(normalized,"depois de amanha"))draft.ReferenceDate=today.AddDays(2);
            else if(AtlasMacroParser.Has(normalized,"amanha"))draft.ReferenceDate=today.AddDays(1);
        }
        if(invalidReference)draft.ReferenceDate=null;
        if(draft.ReferenceDate>today){draft.Paid=false;paymentKnown=true;}

        // Extract a proposed description without pretending missing details were provided.
        var description=text.Trim();
        var noteMatch=Regex.Match(description,@"(?i)\b(?:observa[cç][aã]o|obs|nota)\s*:\s*(?<note>.+)$");
        if(noteMatch.Success){draft.Notes=noteMatch.Groups["note"].Value.Trim();description=description[..noteMatch.Index].Trim();}
        description=Regex.Replace(description,@"(?i)^\s*(?:(?:eu|hoje|ontem|anteontem|amanh[aã]|agora)\s*[,!]?\s+){1,4}","");
        description=Regex.Replace(description,@"(?i)^\s*(?:vou comprar|vou gastar|vou pagar|pagarei|comprarei|gastarei|estou pagando|acabei de comprar|acabei de pagar|quitei|desembolsei|adquiri|contratei|abasteci|almocei|jantei|tive uma despesa|tive um gasto|tenho que pagar|preciso pagar|gasto|pago)\b\s*","");

        description=Regex.Replace(description,@"(?i)^\s*(?:(?:atlas|por favor|pode|poderia)\s*[,!]?\s*){0,3}(?:(?:quero|preciso|pode)\s+)?(?:registrar|registre|registra|cadastrar|cadastre|cadastra|lançar|lance|lança|adicionar|adicione|adiciona|incluir|inclua|inclui|anotar|anote|anota|comprei|gastei|paguei)\s*","");
        if(!string.IsNullOrWhiteSpace(snippet))description=description.Replace(snippet," ",StringComparison.OrdinalIgnoreCase);
        description=Regex.Replace(description,@"(?i)\b(?:em\s+|dia\s+)?\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4}\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:anteontem|depois de amanh[aã]|agora|acabei de)\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:no\s+)?valor\s*(?:de)?\s*(?=$|\s)"," ");
        description=Regex.Replace(description,@"(?i)\b(?:via|em)\s+(?:pix|dinheiro|d[eé]bito|cr[eé]dito|boleto|transfer[eê]ncia)\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:mas\s+)?(?:ainda\s+)?n[aã]o\s+paguei\b.*$"," ");
        description=Regex.Replace(description,@"(?i)^\s*(?:uma?|a|o)?\s*(?:despesa|gasto|compra|conta)\s*(?:de|do|da|com|referente\s+a)?\s*","");
        description=Regex.Replace(description,@"(?i)\b(?:no|na|pelo|pelo\s+cartão|cartao de)\s+(?:cart[aã]o\s+de\s+)?(?:cr[eé]dito|d[eé]bito|pix|boleto|dinheiro|transfer[eê]ncia)\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:parcelad[oa]\s+em\s+|em\s+)?\d{1,3}\s*(?:x|vezes|parcelas)\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:todo m[eê]s|todos os meses|mensalmente|recorrente|despesa mensal|hoje|ontem|amanh[aã])\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:fix[ao]s?|vari[aá]ve(?:l|is))\b"," ");
        description=Regex.Replace(description,@"(?i)\b(?:vence|vencimento)\s+.*$"," ");
        description=Regex.Replace(description,@"\s+"," ").Trim(' ','.',',',';',':','-','?','!');
        description=Regex.Replace(description,@"(?i)^\s*(?:de|da|do|por|um|uma|a|o)\s+","");
        description=Regex.Replace(description,@"(?i)\s+(?:de|da|do|em|por|com|no|na)$","").Trim();
        if(description.Length>250)description=description[..250].Trim();
        if(description.Length>=2 && !Regex.IsMatch(description,@"^\d+$"))draft.Description=description;
        var nonce=Guid.NewGuid();
        draft.IntentToken=protector.Protect($"{user.Id}|{nonce:N}|{DateTime.UtcNow.Ticks}");
        var intro="Entendi. Vou completar apenas os dados necessários para registrar a despesa.";
        return new { answer=intro, draft,
            categories,methods=Methods,paymentKnown,pastPurchase=past,types=new[]{"Fixa","Variável"},
            today=today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
            note="No crédito, o lançamento inicia no mês seguinte à compra. Boletos seguem a data do primeiro boleto. Parcelas e recorrências seguem as regras do ATLAS." };
    }

    public static List<string> ValidateDraft(Draft x,IReadOnlyCollection<string> categories,DateTime today,
        out decimal amountPerEntry,out DateTime firstPostingDate,out bool installment,out bool historical){
        var errors=new List<string>();
        amountPerEntry=0;firstPostingDate=today;installment=false;historical=false;
        if(string.IsNullOrWhiteSpace(x.Description) || x.Description.Trim().Length is <2 or >250)errors.Add("Informe uma descrição com 2 a 250 caracteres.");
        if(!categories.Contains(x.Category))errors.Add("Escolha uma categoria existente na lista.");
        if(x.ExpenseType is not ("Fixa" or "Variável"))errors.Add("Selecione o tipo: Fixa ou Variável.");
        if(!Methods.Contains(x.PaymentMethod))errors.Add("Selecione a forma de pagamento.");
        if(!x.Amount.HasValue||x.Amount<=0||x.Amount>999999999999.99m||
            decimal.Round(x.Amount.GetValueOrDefault(),2)!=x.Amount)
            errors.Add("Informe um valor positivo com até duas casas decimais.");
        if(x.AmountBasis is not ("total" or "installment"))errors.Add("Selecione como informou o valor.");
        if(x.Installments is <1 or >120)errors.Add("A quantidade de parcelas deve estar entre 1 e 120.");
        if(!x.ReferenceDate.HasValue||x.ReferenceDate.Value.Year is <2000 or >2100)
            errors.Add("Selecione uma data de referência válida entre 2000 e 2100.");
        if(x.DueDate?.Year is <2000 or >2100)errors.Add("Data de vencimento inválida.");
        if(x.FirstBillDate?.Year is <2000 or >2100)errors.Add("Data do primeiro boleto inválida.");
        if(x.Notes?.Length>1000)errors.Add("As observações podem ter até 1.000 caracteres.");
        if(x.IsRecurring && x.Installments>1)
            errors.Add("Uma despesa não pode ser recorrente e parcelada ao mesmo tempo.");
        if(x.AmountBasis=="installment" && !ExpenseInstallmentRules.IsInstallment(x.IsRecurring,x.PaymentMethod,x.Installments))
            errors.Add("Informe valor total para uma despesa sem parcelamento.");
        if(x.PaymentMethod=="Boleto"&&!x.FirstBillDate.HasValue)
            errors.Add("Informe a data do primeiro boleto.");
        if((x.PaymentMethod is "Crédito" or "Boleto") && x.Paid)
            errors.Add("No ATLAS, parcelas de Crédito e Boleto são registradas inicialmente como pendentes.");
        if(errors.Count>0)return errors;
        var reference=x.ReferenceDate!.Value.Date;
        try {
            firstPostingDate=x.PaymentMethod switch{
                "Crédito"=>reference.AddMonths(1),
                "Boleto"=>x.FirstBillDate!.Value.Date,
                _=>reference
            };
            installment=ExpenseInstallmentRules.IsInstallment(x.IsRecurring,x.PaymentMethod,x.Installments);
            if(installment && firstPostingDate.AddMonths(x.Installments-1).Year>2100)
                errors.Add("As parcelas ultrapassariam dezembro de 2100.");
            if(firstPostingDate.Year>2100)errors.Add("A data de lançamento ultrapassaria dezembro de 2100.");
        }catch(ArgumentOutOfRangeException) {
            errors.Add("As datas informadas geram parcelas fora do período permitido.");
        }
        historical=x.IsRecurring && firstPostingDate<new DateTime(today.Year,today.Month,1);
        if(historical&&!x.ConfirmHistoricalRecurrence)
            errors.Add("Confirme que a recorrência pode criar lançamentos mensais anteriores ao mês atual.");
        if(installment && x.AmountBasis=="total"){
            var calculated=x.Amount!.Value/x.Installments;
            if(decimal.Round(calculated,2)!=calculated)
                errors.Add("O total não é divisível igualmente entre as parcelas. Informe o valor de cada parcela ou ajuste o total.");
            else amountPerEntry=calculated;
        }else amountPerEntry=x.Amount!.Value;
        if(amountPerEntry<=0||amountPerEntry>999999999999.99m)
            errors.Add("Valor por lançamento inválido.");
        return errors;
    }

    public async Task<object> ConfirmAsync(Draft x,CancellationToken ct){
        Intent? intent;
        try {
            var data=protector.Unprotect(x.IntentToken).Split('|');
            intent=data.Length==3?new Intent(int.Parse(data[0],CultureInfo.InvariantCulture),
                Guid.ParseExact(data[1],"N"),new DateTime(long.Parse(data[2],CultureInfo.InvariantCulture),DateTimeKind.Utc)):null;
        }catch(Exception ex)when(ex is System.Security.Cryptography.CryptographicException or FormatException or ArgumentException or OverflowException) {
            return new {error="Esta confirmação não é mais válida. Descreva a despesa novamente para gerar outra prévia."};
        }
        if(intent is null||intent.UserId!=user.Id||
            DateTime.UtcNow-intent.IssuedUtc>TimeSpan.FromMinutes(20)||
            intent.IssuedUtc>DateTime.UtcNow.AddMinutes(2))
            return new{error="A confirmação expirou. Peça uma nova prévia da despesa."};
        var categories=ExpensesController.DefaultCategories.Concat(await db.Expenses.AsNoTracking()
            .Where(e=>e.UserId==user.Id).Select(e=>e.Category).Distinct().ToListAsync(ct))
            .Distinct().ToHashSet();
        var today=Today();
        var errors=ValidateDraft(x,categories,today,out var amountPerEntry,
            out var firstPostingDate,out var installment,out _);
        if(errors.Count>0)return new {error=string.Join(" ",errors)};
        var nonce=intent.Nonce.ToString("N");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        // App lock serializes double-clicks/retries across multiple web servers; audit
        // marker is committed atomically with the financial rows.
        var connection=db.Database.GetDbConnection();
        await using(var command=connection.CreateCommand()){
            command.Transaction=db.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText="DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; SELECT @r;";
            var param=command.CreateParameter();
            param.ParameterName="@resource";
            param.Value="Atlas.ChatExpense."+user.Id+"."+nonce;
            command.Parameters.Add(param);
            var code=Convert.ToInt32(await command.ExecuteScalarAsync(ct),CultureInfo.InvariantCulture);
            if(code<0){
                logger.LogWarning("Could not acquire expense chat idempotency lock {Code}",code);
                return new {error="O registro está ocupado por outra solicitação. Tente novamente."};
            }
        }
        if(await db.Audits.AsNoTracking().AnyAsync(a=>a.UserId==user.Id &&
            a.Entity=="ChatExpenseConfirmation" && a.EntityId==nonce,ct)){
            await tx.CommitAsync(ct);
            return new {answer="Essa despesa já foi registrada. Não criei um lançamento duplicado.",alreadyRegistered=true};
        }
        var amount=amountPerEntry;
        var category=x.Category;
        var referenceDate=x.ReferenceDate!.Value.Date;
        if(x.IsRecurring){
            var series=new RecurringExpenseSeries {
                UserId=user.Id,Description=x.Description.Trim(),Category=category,
                ExpenseType=x.ExpenseType,Amount=amount,PaymentMethod=x.PaymentMethod,
                StartDate=firstPostingDate,OriginalReferenceDate=referenceDate,Notes=x.Notes,DueDay=x.DueDate?.Day,
                DueMonthOffset=x.DueDate.HasValue
                    ?(x.DueDate.Value.Year-firstPostingDate.Year)*12+
                        x.DueDate.Value.Month-firstPostingDate.Month:0
            };
            db.ExpenseSeries.Add(series);
            recurrence.Revision(user.Id,series.Id,"expense",firstPostingDate,new ExpenseSnapshot(
                series.Description,category,x.ExpenseType,amount,x.PaymentMethod,x.Notes,
                series.DueDay,series.DueMonthOffset));
            db.Expenses.Add(NewEntry(x,category,amount,firstPostingDate,
                x.PaymentMethod is not ("Crédito" or "Boleto")&&x.Paid,
                series.Id,RecurringService.Key(firstPostingDate)));
            audit.Add("CREATE","RecurringExpenseSeries",series.Id,new {
                amount,referenceDate,firstPostingDate,category,origin="CHAT"
            });
        }else if(installment){
            var group=Guid.NewGuid();
            for(var i=0;i<x.Installments;i++){
                var date=RecurringService.OccurrenceDate(firstPostingDate,
                    new DateTime(firstPostingDate.Year,firstPostingDate.Month,1).AddMonths(i));
                var entry=NewEntry(x,category,amount,date,ExpenseInstallmentRules.IsPaidAtCreation(x.PaymentMethod,x.Paid,i),null,null);
                entry.InstallmentGroupId=group;
                entry.InstallmentNumber=i+1;
                entry.InstallmentTotal=x.Installments;
                entry.DueDate=x.DueDate.HasValue?RecurringService.OccurrenceDate(x.DueDate.Value,
                    new DateTime(x.DueDate.Value.Year,x.DueDate.Value.Month,1).AddMonths(i)):null;
                db.Expenses.Add(entry);
            }
            audit.Add("CREATE","ExpenseInstallments",group,new {
                amount,x.Installments,referenceDate,firstPostingDate,category,origin="CHAT"
            });
        }else{
            db.Expenses.Add(NewEntry(x,category,amount,referenceDate,x.Paid,null,null));
            audit.Add("CREATE","ExpenseEntry","chat",new {
                amount,referenceDate,category,origin="CHAT"
            });
        }
        audit.Add("CREATE","ChatExpenseConfirmation",nonce,new{
            x.Description,category,x.PaymentMethod,x.Installments,x.IsRecurring,
            referenceDate,amount,origin="CHAT"
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var shown=installment||x.IsRecurring?firstPostingDate:referenceDate;
        var amountText=amount.ToString("C",Br);
        var message=x.IsRecurring
            ?$"Despesa recorrente registrada: {x.Description.Trim()}, {amountText} por mês, com início em {shown:MM/yyyy}."
            :installment
                ?$"Despesa registrada: {x.Description.Trim()}, {x.Installments} parcela(s) de {amountText}, começando em {shown:MM/yyyy}."
                :$"Despesa registrada: {x.Description.Trim()}, {amountText}, em {shown:dd/MM/yyyy}.";
        return new {answer="Pronto! "+message,registered=true};
    }

    private ExpenseEntry NewEntry(Draft x,string category,decimal amount,DateTime date,
        bool paid,Guid? series,string? key)=>new(){
        UserId=user.Id,Description=x.Description.Trim(),Category=category,
        ExpenseType=x.ExpenseType,PaymentMethod=x.PaymentMethod,Amount=amount,
        Date=date,OriginalReferenceDate=x.ReferenceDate?.Date,DueDate=x.DueDate?.Date,Paid=paid,Notes=x.Notes,
        RecurringSeriesId=series,RecurringOccurrenceKey=key
    };
}
