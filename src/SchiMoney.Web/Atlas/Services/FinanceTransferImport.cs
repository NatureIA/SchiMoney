using System.Text.Json;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;
namespace Atlas.Services;
public static class FinanceTransferImport {
 // One migration to an empty financial account. No replace or silent merging.
 public static async Task ApplyAsync(FinanceTransfer data,FinanceDbContext db,string userId,CancellationToken ct=default){
  data.Validate();
  if(data.Expenses.Count+data.Revenues.Count+data.ExpenseSeries.Count+data.RevenueSeries.Count==0)throw new InvalidDataException("O arquivo não contém movimentações financeiras.");
  await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
  if(string.IsNullOrWhiteSpace(userId))throw new InvalidOperationException("Conta indisponível.");
  if(await db.Expenses.AnyAsync(x=>x.UserId==userId,ct)||await db.Revenues.AnyAsync(x=>x.UserId==userId,ct)||
     await db.ExpenseSeries.AnyAsync(x=>x.UserId==userId,ct)||await db.RevenueSeries.AnyAsync(x=>x.UserId==userId,ct)||
     await db.Revisions.AnyAsync(x=>x.UserId==userId,ct)||await db.Audits.AnyAsync(x=>x.UserId==userId&&x.Entity=="OfflineMigration",ct))
   throw new InvalidOperationException("A importação exige uma conta sem movimentações financeiras e só pode ser realizada uma vez.");
  var em=data.ExpenseSeries.ToDictionary(x=>x.Id,x=>Guid.NewGuid());
  var rm=data.RevenueSeries.ToDictionary(x=>x.Id,x=>Guid.NewGuid());
  var gm=data.Expenses.Where(x=>x.InstallmentGroupId.HasValue).Select(x=>x.InstallmentGroupId!.Value).Distinct().ToDictionary(x=>x,x=>Guid.NewGuid());
  foreach(var x in data.ExpenseSeries){x.UserId=userId;x.Id=em[x.Id];}
  foreach(var x in data.RevenueSeries){x.UserId=userId;x.Id=rm[x.Id];}
  foreach(var x in data.Expenses){x.Id=0;x.UserId=userId;if(x.RecurringSeriesId is Guid s)x.RecurringSeriesId=em[s];if(x.InstallmentGroupId is Guid g)x.InstallmentGroupId=gm[g];}
  foreach(var x in data.Revenues){x.Id=0;x.UserId=userId;if(x.RecurringSeriesId is Guid s)x.RecurringSeriesId=rm[s];}
  foreach(var x in data.Revisions){x.Id=0;x.UserId=userId;x.SeriesId=x.Kind=="expense"?em[x.SeriesId]:rm[x.SeriesId];}
  var existing=await db.RevenueItems.Where(x=>x.UserId==userId).ToListAsync(ct);
  foreach(var x in data.Items){var old=existing.FirstOrDefault(i=>string.Equals(i.Name,x.Name,StringComparison.OrdinalIgnoreCase));if(old!=null){old.Active=x.Active;old.Price=x.Price;}else{x.Id=0;x.UserId=userId;db.RevenueItems.Add(x);}}
  db.ExpenseSeries.AddRange(data.ExpenseSeries);db.RevenueSeries.AddRange(data.RevenueSeries);db.Expenses.AddRange(data.Expenses);db.Revenues.AddRange(data.Revenues);db.Revisions.AddRange(data.Revisions);
  db.Audits.Add(new AuditLog{UserId=userId,Action="IMPORT",Entity="OfflineMigration",EntityId="v1",Details=JsonSerializer.Serialize(new{expenses=data.Expenses.Count,revenues=data.Revenues.Count,expenseSeries=data.ExpenseSeries.Count,revenueSeries=data.RevenueSeries.Count,revisions=data.Revisions.Count})});
  await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
 }
}
