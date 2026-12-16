using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;
namespace Atlas.Services;

// Portable financial data only. Not a SQLite backup or an authentication token.
public sealed class FinanceTransfer {
 [JsonRequired] public int Version {get;set;}=2;
 [JsonRequired] public List<ExpenseEntry> Expenses {get;set;}=[];
 [JsonRequired] public List<RevenueEntry> Revenues {get;set;}=[];
 [JsonRequired] public List<RecurringExpenseSeries> ExpenseSeries {get;set;}=[];
 [JsonRequired] public List<RecurringRevenueSeries> RevenueSeries {get;set;}=[];
 [JsonRequired] public List<RevenueItem> Items {get;set;}=[];
 [JsonRequired] public List<SeriesRevision> Revisions {get;set;}=[];
 public const int MaxBytes=32*1024*1024;
 private static readonly byte[] Magic=Encoding.ASCII.GetBytes("ATLX0002");
 public static async Task<FinanceTransfer> ReadAsync(FinanceDbContext db,string userId,CancellationToken ct=default) {
  var t=new FinanceTransfer {
   Expenses=await db.Expenses.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct),
   Revenues=await db.Revenues.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct),
   ExpenseSeries=await db.ExpenseSeries.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct),
   RevenueSeries=await db.RevenueSeries.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct),
   Items=await db.RevenueItems.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct),
   Revisions=await db.Revisions.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct)
  };
  foreach(var x in t.Expenses)x.UserId="";foreach(var x in t.Revenues)x.UserId="";
  foreach(var x in t.ExpenseSeries)x.UserId="";foreach(var x in t.RevenueSeries)x.UserId="";
  foreach(var x in t.Items)x.UserId="";foreach(var x in t.Revisions)x.UserId="";
  return t;
 }
 // Migration files are deliberately password-free and not encrypted.
 // SHA-256 detects accidental corruption; it does not authenticate the file's origin.
 private const int HeaderBytes=40;
 public byte[] Serialize(){
  Validate();var payload=JsonSerializer.SerializeToUtf8Bytes(this);
  if(payload.Length>MaxBytes-HeaderBytes)throw new InvalidDataException("Arquivo acima do limite de 32 MB.");
  var result=new byte[HeaderBytes+payload.Length];
  Magic.CopyTo(result,0);SHA256.HashData(payload).CopyTo(result,8);
  payload.CopyTo(result,HeaderBytes);
  return result;
 }
 public static FinanceTransfer Deserialize(byte[] data){
  if(data.Length<=HeaderBytes||data.Length>MaxBytes||!data.AsSpan(0,8).SequenceEqual(Magic))
   throw new InvalidDataException("Arquivo de migração inválido ou de versão anterior.");
  var payload=data.AsSpan(HeaderBytes);
  if(!CryptographicOperations.FixedTimeEquals(data.AsSpan(8,32),SHA256.HashData(payload)))
   throw new InvalidDataException("Arquivo de migração corrompido.");
  // The ATLAS Offline format uses numeric user IDs; business Identity IDs are strings.
  // The authenticated account is the sole owner, never the supplied file.
  var node=System.Text.Json.Nodes.JsonNode.Parse(payload) as System.Text.Json.Nodes.JsonObject ?? throw new InvalidDataException("Arquivo vazio.");
  foreach(var key in new[]{"Expenses","Revenues","ExpenseSeries","RevenueSeries","Items","Revisions"}) {
   if(node[key] is System.Text.Json.Nodes.JsonArray rows)
    foreach(var row in rows) if(row is System.Text.Json.Nodes.JsonObject record) record["UserId"]="";
  }
  var result=node.Deserialize<FinanceTransfer>()??throw new InvalidDataException("Arquivo vazio.");
  result.Validate();return result;
 }
 private static void Require(bool ok){if(!ok)throw new InvalidDataException("Dados financeiros incompatíveis ou inválidos.");}
 private static bool Text(string? v,int max,bool required=false)=>v==null?!required:v.Length<=max&&(!required||!string.IsNullOrWhiteSpace(v));
 private static bool Amount(decimal v)=>v>0&&v<=999999999999.99m&&decimal.Round(v,2)==v;
 private static bool Date(DateTime v)=>v.Year>=1900&&v.Year<=2200;
 private static bool DateOpt(DateTime? v)=>v==null||Date(v.Value);
 private static bool Method(string? v,bool expense)=>(v is "Pix" or "Dinheiro" or "Débito" or "Crédito" or "Transferência")||(expense&&v=="Boleto");
 private static bool Type(string? v)=>v is "Fixa" or "Variável";
 private static bool Day(int? d)=>d==null||d is >=1 and <=31;
 private static bool Offset(int n)=>n is >=-1200 and <=1200;
 private static bool EF(string? d,string? c,string? t,decimal a,string? m,string? n)=>Text(d,250,true)&&Text(c,100,true)&&Type(t)&&Amount(a)&&Method(m,true)&&Text(n,1000);
 private static bool RF(string? d,decimal a,string? m,string? r,string? n)=>Text(d,160,true)&&Amount(a)&&Method(m,false)&&Text(r,160)&&Text(n,1000);
 private static bool Occurrence(Guid? id,string? key,HashSet<Guid> ids)=>id==null?key==null:ids.Contains(id.Value)&&key!=null&&DateTime.TryParseExact(key+"-01","yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var d)&&Date(d);
 public void Validate(){
  Require(Version==2&&Expenses!=null&&Revenues!=null&&ExpenseSeries!=null&&RevenueSeries!=null&&Items!=null&&Revisions!=null);
  Require((long)Expenses.Count+Revenues.Count+ExpenseSeries.Count+RevenueSeries.Count+Items.Count+Revisions.Count<=100000);
  Require(Expenses.All(x=>x!=null)&&Revenues.All(x=>x!=null)&&ExpenseSeries.All(x=>x!=null)&&RevenueSeries.All(x=>x!=null)&&Items.All(x=>x!=null)&&Revisions.All(x=>x!=null));
  var es=ExpenseSeries.Select(x=>x.Id).ToHashSet();var rs=RevenueSeries.Select(x=>x.Id).ToHashSet();
  Require(es.Count==ExpenseSeries.Count&&rs.Count==RevenueSeries.Count&&!es.Contains(Guid.Empty)&&!rs.Contains(Guid.Empty));
  foreach(var x in ExpenseSeries)Require(EF(x.Description,x.Category,x.ExpenseType,x.Amount,x.PaymentMethod,x.Notes)&&Date(x.StartDate)&&DateOpt(x.EndDate)&&DateOpt(x.OriginalReferenceDate)&&Day(x.DueDay)&&Offset(x.DueMonthOffset));
  foreach(var x in RevenueSeries)Require(RF(x.RevenueItemName,x.Amount,x.PaymentMethod,x.ReferenceName,x.Notes)&&Date(x.StartDate)&&DateOpt(x.EndDate)&&Day(x.ReceiptDay)&&Offset(x.ReceiptMonthOffset));
  foreach(var x in Expenses){
   Require(EF(x.Description,x.Category,x.ExpenseType,x.Amount,x.PaymentMethod,x.Notes)&&Date(x.Date)&&DateOpt(x.DueDate)&&DateOpt(x.OriginalReferenceDate)&&Occurrence(x.RecurringSeriesId,x.RecurringOccurrenceKey,es));
   Require(x.InstallmentGroupId==null?(x.InstallmentNumber==null&&x.InstallmentTotal==null):(x.InstallmentGroupId!=Guid.Empty&&x.RecurringSeriesId==null&&x.InstallmentNumber is >=1 and <=120&&x.InstallmentTotal is >=1 and <=120&&x.InstallmentNumber<=x.InstallmentTotal));
  }
  foreach(var x in Revenues)Require(RF(x.RevenueItemName,x.Amount,x.PaymentMethod,x.ReferenceName,x.Notes)&&Date(x.Date)&&DateOpt(x.ExpectedReceiptDate)&&DateOpt(x.ReceivedDate)&&Occurrence(x.RecurringSeriesId,x.RecurringOccurrenceKey,rs));
  Require(!Expenses.Where(x=>x.RecurringSeriesId!=null).GroupBy(x=>(x.RecurringSeriesId,x.RecurringOccurrenceKey)).Any(g=>g.Count()>1));
  Require(!Revenues.Where(x=>x.RecurringSeriesId!=null).GroupBy(x=>(x.RecurringSeriesId,x.RecurringOccurrenceKey)).Any(g=>g.Count()>1));
  Require(!Expenses.Where(x=>x.InstallmentGroupId!=null).GroupBy(x=>(x.InstallmentGroupId,x.InstallmentNumber)).Any(g=>g.Count()>1));
  foreach(var x in Items)Require(Text(x.Name,160,true)&&x.Price>=0&&x.Price<=999999999999.99m&&decimal.Round(x.Price,2)==x.Price);
  Require(!Items.GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1));
  foreach(var x in Revisions){
   Require(Date(x.EffectiveMonth)&&x.EffectiveMonth.Day==1&&Text(x.SnapshotJson,8192,true));
   if(x.Kind=="expense"){
    Require(es.Contains(x.SeriesId));var p=JsonSerializer.Deserialize<ExpenseSnapshot>(x.SnapshotJson);
    Require(p!=null&&EF(p.Description,p.Category,p.ExpenseType,p.Amount,p.PaymentMethod,p.Notes)&&Day(p.DueDay)&&Offset(p.DueMonthOffset));
   }else if(x.Kind=="revenue"){
    Require(rs.Contains(x.SeriesId));var p=JsonSerializer.Deserialize<RevenueSnapshot>(x.SnapshotJson);
    Require(p!=null&&RF(p.RevenueItemName,p.Amount,p.PaymentMethod,p.ReferenceName,p.Notes)&&Day(p.ReceiptDay)&&Offset(p.ReceiptMonthOffset));
   }else Require(false);
  }
  Require(!Revisions.GroupBy(x=>(x.Kind,x.SeriesId,x.EffectiveMonth)).Any(g=>g.Count()>1));
 }
}
