using System.Text.Json;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;
using SchiMoney.Web.Data;

namespace Atlas.Services;

public sealed class LegacySchiMoneyImporter(AppDbContext legacy, FinanceDbContext finance)
{
    public async Task ImportAsync(CancellationToken ct = default)
    {
        var users = new HashSet<string>(StringComparer.Ordinal);
        users.UnionWith(await legacy.BarbershopSales.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct));
        users.UnionWith(await legacy.BarbershopExpenses.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct));
        users.UnionWith(await legacy.BarbershopServices.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct));
        users.UnionWith(await legacy.BarbershopRecurringSales.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct));
        users.UnionWith(await legacy.BarbershopRecurringExpenses.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct));
        users.UnionWith(await legacy.FinancialGoals.AsNoTracking().Where(x => x.Module == "Barbearia").Select(x => x.UserId).Distinct().ToListAsync(ct));

        foreach (var userId in users)
        {
            if (await finance.Audits.AsNoTracking().AnyAsync(x => x.UserId == userId && x.Entity == "SchiMoneyLegacyImport", ct))
                continue;

            await using var tx = await finance.Database.BeginTransactionAsync(ct);
            var revenueSeriesMap = new Dictionary<int, Guid>();
            var expenseSeriesMap = new Dictionary<int, Guid>();
            var installmentMap = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

            var oldRevenueSeries = await legacy.BarbershopRecurringSales.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct);
            foreach (var old in oldRevenueSeries)
            {
                var id = Guid.NewGuid();
                revenueSeriesMap[old.Id] = id;
                finance.RevenueSeries.Add(new RecurringRevenueSeries
                {
                    Id=id, UserId=userId, RevenueItemName=old.ServiceName, Amount=old.Amount,
                    PaymentMethod=old.PaymentMethod, ReferenceName=old.CustomerName, Notes=old.Notes,
                    StartDate=old.StartDate.Date, EndDate=old.EndDate?.Date, ReceiptDay=old.StartDate.Day,
                    ReceiptMonthOffset=0, FutureReceived=true, Active=old.Active,
                    CreatedAt=old.CreatedAt, UpdatedAt=old.UpdatedAt
                });
                finance.Revisions.Add(new SeriesRevision
                {
                    UserId=userId, SeriesId=id, Kind="revenue",
                    EffectiveMonth=new DateTime(old.StartDate.Year,old.StartDate.Month,1),
                    SnapshotJson=JsonSerializer.Serialize(new RevenueSnapshot(
                        old.ServiceName,old.Amount,old.PaymentMethod,old.CustomerName,old.Notes,old.StartDate.Day,0,true))
                });
            }

            var oldExpenseSeries = await legacy.BarbershopRecurringExpenses.AsNoTracking().Where(x => x.UserId == userId).ToListAsync(ct);
            foreach (var old in oldExpenseSeries)
            {
                var id = Guid.NewGuid();
                expenseSeriesMap[old.Id] = id;
                finance.ExpenseSeries.Add(new RecurringExpenseSeries
                {
                    Id=id, UserId=userId, Description=old.Description, Category=old.Category,
                    ExpenseType=old.ExpenseType, Amount=old.Amount, PaymentMethod=old.PaymentMethod,
                    StartDate=old.StartDate.Date, EndDate=old.EndDate?.Date,
                    OriginalReferenceDate=old.StartDate.Date, DueDay=null, DueMonthOffset=0,
                    Active=old.Active, Notes=old.Notes, CreatedAt=old.CreatedAt, UpdatedAt=old.UpdatedAt
                });
                finance.Revisions.Add(new SeriesRevision
                {
                    UserId=userId, SeriesId=id, Kind="expense",
                    EffectiveMonth=new DateTime(old.StartDate.Year,old.StartDate.Month,1),
                    SnapshotJson=JsonSerializer.Serialize(new ExpenseSnapshot(
                        old.Description,old.Category,old.ExpenseType,old.Amount,old.PaymentMethod,old.Notes))
                });
            }

            var oldSales = await legacy.BarbershopSales.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct);
            foreach (var old in oldSales)
            {
                finance.Revenues.Add(new RevenueEntry
                {
                    UserId=userId, RevenueItemName=old.ServiceName, Amount=old.Amount,
                    PaymentMethod=old.PaymentMethod, Date=old.Date.Date,
                    ExpectedReceiptDate=old.Date.Date, ReceivedDate=old.Date.Date, Received=true,
                    ReferenceName=old.CustomerName, Notes=old.Notes,
                    RecurringSeriesId=old.RecurringSeriesId is int sid && revenueSeriesMap.TryGetValue(sid,out var mapped) ? mapped : null,
                    RecurringOccurrenceKey=old.RecurringOccurrenceKey, CreatedAt=old.CreatedAt
                });
            }

            var oldExpenses = await legacy.BarbershopExpenses.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync(ct);
            foreach (var old in oldExpenses)
            {
                Guid? group=null;
                if (!string.IsNullOrWhiteSpace(old.InstallmentGroupId))
                {
                    if (!installmentMap.TryGetValue(old.InstallmentGroupId,out var mappedGroup))
                    {
                        mappedGroup=Guid.NewGuid();
                        installmentMap[old.InstallmentGroupId]=mappedGroup;
                    }
                    group=mappedGroup;
                }

                finance.Expenses.Add(new ExpenseEntry
                {
                    UserId=userId, Description=old.Description, Category=old.Category,
                    ExpenseType=old.ExpenseType, Amount=old.Amount, PaymentMethod=old.PaymentMethod,
                    Date=old.Date.Date, OriginalReferenceDate=old.Date.Date, DueDate=old.DueDate?.Date,
                    Paid=old.Paid, InstallmentGroupId=group, InstallmentNumber=old.InstallmentNumber,
                    InstallmentTotal=old.InstallmentTotal,
                    RecurringSeriesId=old.RecurringSeriesId is int sid && expenseSeriesMap.TryGetValue(sid,out var mapped) ? mapped : null,
                    RecurringOccurrenceKey=old.RecurringOccurrenceKey, Notes=old.Notes, CreatedAt=old.CreatedAt
                });
            }

            var services=await legacy.BarbershopServices.AsNoTracking().Where(x=>x.UserId==userId).ToListAsync(ct);
            foreach (var item in services.GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
                         .Select(g=>g.OrderByDescending(x=>x.Active).ThenBy(x=>x.Id).First()))
                finance.RevenueItems.Add(new RevenueItem
                {
                    UserId=userId,Name=item.Name,Price=item.Price,Active=item.Active,CreatedAt=item.CreatedAt
                });

            var goals=await legacy.FinancialGoals.AsNoTracking()
                .Where(x=>x.UserId==userId && x.Module=="Barbearia").ToListAsync(ct);
            foreach(var goal in goals)
                finance.Goals.Add(new FinancialGoal
                {
                    UserId=userId,Name=goal.Name,TargetAmount=goal.TargetAmount,
                    CurrentAmount=goal.CurrentAmount,Deadline=goal.Deadline?.Date
                });

            finance.Audits.Add(new AuditLog
            {
                UserId=userId,Action="IMPORT",Entity="SchiMoneyLegacyImport",EntityId="v1",
                Details=JsonSerializer.Serialize(new
                {
                    revenues=oldSales.Count,expenses=oldExpenses.Count,revenueSeries=oldRevenueSeries.Count,
                    expenseSeries=oldExpenseSeries.Count,items=services.Count,goals=goals.Count
                })
            });

            await finance.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
}
