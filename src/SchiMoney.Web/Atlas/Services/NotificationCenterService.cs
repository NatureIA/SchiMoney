using System.Globalization;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Services;

// History is persisted in SQL Server, independently of browser permissions and VAPID.
// A unique (UserId,DedupeKey) constraint plus a locked conditional insert makes
// concurrent page visits and scheduled retries safe.
public sealed class NotificationCenterService(
    FinanceDbContext db, RecurringService recurring, ILogger<NotificationCenterService> logger)
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly TimeZoneInfo Brasilia =
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static DateTime TodayBrasilia() =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,Brasilia).Date;

    public async Task<AtlasNotificationPreference> PreferencesAsync(string userId,CancellationToken ct=default) =>
        await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(x=>x.UserId==userId,ct)
        ?? new AtlasNotificationPreference{UserId=userId};

    public async Task<int> UnreadAsync(string userId,CancellationToken ct=default) =>
        await db.Notifications.CountAsync(x=>x.UserId==userId && x.ReadAtUtc==null,ct);

    private sealed record Candidate(string Key,string Kind,string Title,string Body,string Url);

    public async Task<int> SyncUserAsync(string userId,CancellationToken ct=default)
    {
        if(string.IsNullOrWhiteSpace(userId))return 0;
        var preferences=await PreferencesAsync(userId,ct);
        var today=TodayBrasilia();
        var nextWeek=today.AddDays(7);
        // The same deterministic recurrence engine is used by the finance pages.
        await recurring.EnsureThroughAsync(userId,nextWeek,ct);

        var candidates=new List<Candidate>();
        var expenses=await db.Expenses.AsNoTracking()
            .Where(x=>x.UserId==userId && !x.Paid && x.DueDate!=null && x.DueDate<=nextWeek)
            .OrderByDescending(x=>x.DueDate).Take(600)
            .Select(x=>new{x.Id,x.Description,x.Amount,x.DueDate}).ToListAsync(ct);

        foreach(var row in expenses)
        {
            var due=row.DueDate!.Value.Date;
            var kind=due<today?"expense_overdue":due==today?"expense_today":"expense_upcoming";
            if(kind=="expense_overdue"&&!preferences.ExpenseOverdue ||
               kind=="expense_today"&&!preferences.ExpenseToday ||
               kind=="expense_upcoming"&&!preferences.ExpenseUpcoming)continue;
            var title=kind switch {
                "expense_overdue"=>"Despesa vencida: "+row.Description,
                "expense_today"=>"Vence hoje: "+row.Description,
                _=>"Próximo vencimento: "+row.Description
            };
            if(title.Length>180)title=title[..180];
            var body=kind switch {
                "expense_overdue"=>$"{row.Amount.ToString("C",Pt)} · Venceu em {due:dd/MM/yyyy}.",
                "expense_today"=>$"{row.Amount.ToString("C",Pt)} · Vencimento hoje ({due:dd/MM/yyyy}).",
                _=>$"{row.Amount.ToString("C",Pt)} · Vence em {due:dd/MM/yyyy}."
            };
            candidates.Add(new Candidate($"expense:{row.Id}:{due:yyyyMMdd}:{kind}",kind,
                title,body,$"/Expenses/Edit/{row.Id}"));
        }

        if(preferences.ExpenseUndated)
        {
            var withoutDate=await db.Expenses.AsNoTracking()
                .Where(x=>x.UserId==userId && !x.Paid && x.DueDate==null && x.Date<=today)
                .OrderByDescending(x=>x.Date).Take(150)
                .Select(x=>new{x.Id,x.Description,x.Amount}).ToListAsync(ct);
            foreach(var row in withoutDate)
                candidates.Add(new Candidate($"expense:{row.Id}:undated","expense_undated",
                    ("Despesa sem vencimento: "+row.Description)[..Math.Min(180,
                        ("Despesa sem vencimento: "+row.Description).Length)],
                    $"{row.Amount.ToString("C",Pt)} · Informe uma data para acompanhar o vencimento.",
                    $"/Expenses/Edit/{row.Id}"));
        }

        if(preferences.RevenuePending)
        {
            var revenues=await db.Revenues.AsNoTracking()
                .Where(x=>x.UserId==userId && !x.Received &&
                    x.ExpectedReceiptDate!=null && x.ExpectedReceiptDate<=nextWeek)
                .OrderByDescending(x=>x.ExpectedReceiptDate).Take(600)
                .Select(x=>new{x.Id,x.RevenueItemName,x.Amount,x.ExpectedReceiptDate}).ToListAsync(ct);
            foreach(var row in revenues)
            {
                var due=row.ExpectedReceiptDate!.Value.Date;
                var kind=due<today?"revenue_overdue":due==today?"revenue_today":"revenue_upcoming";
                var title=kind switch {
                    "revenue_overdue"=>"Recebimento atrasado: "+row.RevenueItemName,
                    "revenue_today"=>"Recebimento previsto hoje: "+row.RevenueItemName,
                    _=>"Recebimento próximo: "+row.RevenueItemName
                };
                if(title.Length>180)title=title[..180];
                candidates.Add(new Candidate($"revenue:{row.Id}:{due:yyyyMMdd}:{kind}",kind,
                    title,$"{row.Amount.ToString("C",Pt)} · Previsão: {due:dd/MM/yyyy}.",
                    $"/Revenue/Edit/{row.Id}"));
            }
        }
        if(candidates.Count==0)return 0;
        // Query only the user's candidate keys. Never read another user's history.
        var keys=candidates.Select(x=>x.Key).Distinct().ToArray();
        var present=(await db.Notifications.AsNoTracking()
            .Where(x=>x.UserId==userId && keys.Contains(x.DedupeKey))
            .Select(x=>x.DedupeKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var added=0;
        foreach(var item in candidates)
        {
            if(!present.Add(item.Key))continue;
            // Lock the unique key range. Both scheduled and interactive generation
            // may attempt the same event; one insert wins without duplicate alerts.
            var rows=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO dbo.AtlasUserNotifications
                    (UserId,DedupeKey,Kind,Title,Body,Url,CreatedAtUtc,ReadAtUtc)
                SELECT {userId},{item.Key},{item.Kind},{item.Title},{item.Body},{item.Url},SYSUTCDATETIME(),NULL
                WHERE NOT EXISTS
                    (SELECT 1 FROM dbo.AtlasUserNotifications WITH (UPDLOCK,HOLDLOCK)
                     WHERE UserId={userId} AND DedupeKey={item.Key});
                """,ct);
            if(rows>0)added++;
        }
        return added;
    }

    // Scheduled dispatch also creates in-app history for users without push devices.
    public async Task<int> SyncAllActiveUsersAsync(CancellationToken ct=default)
    {
        var userIds=(await db.Expenses.AsNoTracking().Select(x=>x.UserId)
            .Concat(db.Revenues.AsNoTracking().Select(x=>x.UserId))
            .Concat(db.PushDevices.AsNoTracking().Select(x=>x.UserId))
            .Distinct().ToListAsync(ct))
            .OrderBy(x=>x,StringComparer.Ordinal).ToList();
        var added=0;
        foreach(var userId in userIds)
        {
            ct.ThrowIfCancellationRequested();
            try { added+=await SyncUserAsync(userId,ct); }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
            catch(Exception e) {
                logger.LogError(e,"ATLAS notification center sync failed for user {UserId}",userId);
            }
        }
        return added;
    }
}
