using Atlas.Data;
using Atlas.Domain;
using Atlas.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SchiMoney.Web.Controllers;

[Authorize]
public sealed class NotificationsController(
    FinanceDbContext db,CurrentUser current,NotificationCenterService center,
    PushReminderService reminders) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page=1,CancellationToken ct=default)
    {
        if(page<1 || page>100000)return BadRequest();
        await center.SyncUserAsync(current.Id,ct);
        const int size=40;
        var query=db.Notifications.AsNoTracking().Where(x=>x.UserId==current.Id);
        var total=await query.CountAsync(ct);
        var totalPages=Math.Max(1,(int)Math.Ceiling(total/(double)size));
        if(page>totalPages)page=totalPages;
        var items=await query.OrderByDescending(x=>x.CreatedAtUtc).ThenByDescending(x=>x.Id)
            .Skip((page-1)*size).Take(size).ToListAsync(ct);
        var unread=await center.UnreadAsync(current.Id,ct);
        var devices=await db.PushDevices.AsNoTracking()
            .Where(x=>x.UserId==current.Id)
            .OrderByDescending(x=>x.Active).ThenByDescending(x=>x.CreatedAt)
            .Take(30).ToListAsync(ct);
        return View(new AtlasNotificationCenterVm {
            Items=items,Unread=unread,Page=page,TotalPages=totalPages,Devices=devices,
            Preferences=await center.PreferencesAsync(current.Id,ct),
            PushConfigured=reminders.IsConfigured
        });
    }

    [HttpGet]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        // The frequent header badge is read-only: scheduled delivery and the center page create notifications.
        return Json(new {unread=await center.UnreadAsync(current.Id,ct)});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(long id,int page=1,CancellationToken ct=default)
    {
        await db.Notifications.Where(x=>x.Id==id && x.UserId==current.Id && x.ReadAtUtc==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReadAtUtc,(DateTime?)DateTime.UtcNow),ct);
        return RedirectToAction(nameof(Index),new{page=Math.Clamp(page,1,100000)});
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await db.Notifications.Where(x=>x.UserId==current.Id && x.ReadAtUtc==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReadAtUtc,(DateTime?)DateTime.UtcNow),ct);
        TempData["Success"]="Todas as notificações foram marcadas como lidas.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePreferences(AtlasNotificationPreferencesInput input,CancellationToken ct)
    {
        // Primary key UserId always comes from the authenticated identity.
        // Hold the unique-key range lock until commit to avoid concurrent first-save races.
        await using var transaction=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            IF EXISTS (SELECT 1 FROM dbo.AtlasNotificationPreferences WITH (UPDLOCK,HOLDLOCK)
                       WHERE UserId={current.Id})
            BEGIN
                UPDATE dbo.AtlasNotificationPreferences SET
                    ExpenseOverdue={input.ExpenseOverdue},
                    ExpenseToday={input.ExpenseToday},
                    ExpenseUpcoming={input.ExpenseUpcoming},
                    ExpenseUndated={input.ExpenseUndated},
                    RevenuePending={input.RevenuePending},
                    PushEnabled={input.PushEnabled}
                WHERE UserId={current.Id};
            END
            ELSE
            BEGIN
                INSERT INTO dbo.AtlasNotificationPreferences
                    (UserId,ExpenseOverdue,ExpenseToday,ExpenseUpcoming,ExpenseUndated,RevenuePending,PushEnabled)
                VALUES ({current.Id},{input.ExpenseOverdue},{input.ExpenseToday},
                    {input.ExpenseUpcoming},{input.ExpenseUndated},{input.RevenuePending},{input.PushEnabled});
            END
            """,ct);
        await transaction.CommitAsync(ct);
        TempData["Success"]="Preferências salvas. Os próximos avisos respeitarão suas escolhas; o histórico foi preservado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> DisableDevice(long id,CancellationToken ct)
    {
        var changed=await db.PushDevices.Where(x=>x.Id==id && x.UserId==current.Id && x.Active)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Active,false),ct);
        TempData[changed>0?"Success":"Error"]=changed>0
            ?"Dispositivo desativado. Ele não receberá novos avisos do ATLAS."
            :"Dispositivo não encontrado ou já desativado.";
        return RedirectToAction(nameof(Index));
    }
}
