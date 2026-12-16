using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.Data;
using Atlas.Domain;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace Atlas.Services;

public sealed class PushReminderService(
    FinanceDbContext db,
    RecurringService recurring,
    NotificationCenterService center,
    IConfiguration config,
    ILogger<PushReminderService> logger)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(config["ATLAS_VAPID_PUBLIC_KEY"]) &&
        !string.IsNullOrWhiteSpace(config["ATLAS_VAPID_PRIVATE_KEY"]) &&
        !string.IsNullOrWhiteSpace(config["ATLAS_VAPID_SUBJECT"]) &&
        !string.IsNullOrWhiteSpace(config["ATLAS_PUSH_JOB_KEY"]);

    public string PublicKey => config["ATLAS_VAPID_PUBLIC_KEY"] ?? "";

    private string ReceiptToken(long id, DateTime day, int slot) {
        var message=Encoding.UTF8.GetBytes($"{id}|{day:yyyyMMdd}|{slot}");
        var key=Encoding.UTF8.GetBytes(config["ATLAS_PUSH_JOB_KEY"] ?? "");
        return Convert.ToHexString(HMACSHA256.HashData(key,message));
    }

    public async Task<bool> ConfirmDisplayAsync(PushReceiptInput input,CancellationToken ct) {
        if(!IsConfigured || input.DeviceId<=0 ||
           !DateTime.TryParseExact(input.Day,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out var day) ||
           input.Slot is not (8 or 12 or 15 or 18) || input.Token.Length!=64 ||
           !System.Text.RegularExpressions.Regex.IsMatch(input.Token,"\\A[0-9A-Fa-f]{64}\\z"))return false;
        var expected=ReceiptToken(input.DeviceId,day,input.Slot);
        if(!CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),Encoding.ASCII.GetBytes(input.Token.ToUpperInvariant())))return false;
        return await db.PushDevices.Where(x=>x.Id==input.DeviceId && x.Active &&
            x.LastNotifiedDay==day && x.LastNotifiedSlot==input.Slot)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.LastDisplayedUtc,(DateTime?)DateTime.UtcNow),ct)>0;
    }

    public static string HashEndpoint(string endpoint) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));

    public static bool IsValidEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 ||
            !uri.IsDefaultPort || uri.AbsolutePath.Length < 2) return false;
        var host=uri.IdnHost.ToLowerInvariant();
        return host is "fcm.googleapis.com" or "fcmregistrations.googleapis.com"
            or "updates.push.services.mozilla.com" or "push.services.mozilla.com"
            or "web.push.apple.com" or "wns2-par02p.notify.windows.com"
            || host.EndsWith(".push.apple.com", StringComparison.Ordinal)
            || host.EndsWith(".notify.windows.com", StringComparison.Ordinal);
    }

    private static readonly TimeZoneInfo BrasiliaTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<int> SendDailyAsync(CancellationToken ct)
    {
        // Generate durable in-app records for all active users, including those
        // without a push subscription or with notifications blocked in the browser.
        var newAlerts=await center.SyncAllActiveUsersAsync(ct);
        logger.LogInformation("ATLAS in-app notification center: {Count} new event(s).",newAlerts);
        if (!IsConfigured) return 0;

        // GitHub triggers only at 08/12/15/18 Brasilia. If a scheduled job
        // starts late, accept it for the current window instead of discarding it.
        // No worker runs in the app/browser and no extra cron jobs are needed.
        var localNow=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,BrasiliaTimeZone);
        var slot=localNow.Hour switch { >=18=>18, >=15=>15, >=12=>12, >=8=>8, _=>0 };
        if(slot==0)return 0;
        var today=localNow.Date;
        // Competence is a month, not a bill due date. Include ALL of this month
        // plus historical pending expenses, regardless of the day stored in Date.
        var firstDayNextMonth=new DateTime(today.Year,today.Month,1).AddMonths(1);
        var devices=await db.PushDevices.AsNoTracking()
            .Where(x=>x.Active && (x.LastNotifiedDay==null || x.LastNotifiedDay<today ||
                (x.LastNotifiedDay==today && (x.LastNotifiedSlot==null || x.LastNotifiedSlot<slot))))
            .OrderBy(x=>x.Id).Take(1000).ToListAsync(ct);
        var users=devices.Select(x=>x.UserId).Distinct().ToList();
        logger.LogInformation("ATLAS push dispatch slot {Slot} date {Day}: {Devices} device(s), {Users} user(s) pending evaluation.",
            slot,today,devices.Count,users.Count);
        var sent=0;
        var client=new WebPushClient();
        var vapid=new VapidDetails(
            config["ATLAS_VAPID_SUBJECT"]!,
            config["ATLAS_VAPID_PUBLIC_KEY"]!,
            config["ATLAS_VAPID_PRIVATE_KEY"]!);
        foreach(var userId in users)
        {
            ct.ThrowIfCancellationRequested();
            var preferences=await center.PreferencesAsync(userId,ct);
            if(!preferences.PushEnabled)continue;
            try {
                await recurring.EnsureThroughAsync(userId,today.AddDays(7),ct);
            } catch(Exception e) {
                logger.LogError(e,"ATLAS push: falha na atualização de recorrência para usuário {UserId}",userId);
                continue;
            }
            // Recalculate per user at each window. Due dates are independent from
            // accounting competence; undated entries remain a separate category.
            var pending=await db.Expenses.AsNoTracking()
                .Where(x=>x.UserId==userId && !x.Paid &&
                    (x.DueDate!=null || x.Date<firstDayNextMonth))
                .Select(x=>new {x.Date,x.DueDate})
                .ToListAsync(ct);
            var overdue=pending.Count(x=>x.DueDate.HasValue && x.DueDate.Value.Date<today);
            var dueToday=pending.Count(x=>x.DueDate.HasValue && x.DueDate.Value.Date==today);
            var dueTomorrow=pending.Count(x=>x.DueDate.HasValue && x.DueDate.Value.Date==today.AddDays(1));
            var withinThree=pending.Count(x=>x.DueDate.HasValue && x.DueDate.Value.Date>=today.AddDays(2) && x.DueDate.Value.Date<=today.AddDays(3));
            var withinSeven=pending.Count(x=>x.DueDate.HasValue && x.DueDate.Value.Date>=today.AddDays(4) && x.DueDate.Value.Date<=today.AddDays(7));
            var undated=pending.Count(x=>!x.DueDate.HasValue && x.Date<firstDayNextMonth);

            // The four windows are opportunities, not mandatory messages:
            // 08h: overall summary, including undated competence commitments.
            // 12h and 15h: only overdue or due today.
            // 18h: overdue, due today, or due tomorrow.
            var parts=new List<string>();
            if(overdue>0 && preferences.ExpenseOverdue)parts.Add($"{overdue} vencida(s)");
            if(dueToday>0 && preferences.ExpenseToday)parts.Add($"{dueToday} vence(m) hoje");
            if(slot is 8 or 18 && dueTomorrow>0 && preferences.ExpenseUpcoming)parts.Add($"{dueTomorrow} vence(m) amanhã");
            if(slot==8) {
                if(withinThree>0 && preferences.ExpenseUpcoming)parts.Add($"{withinThree} vence(m) em 2–3 dias");
                if(withinSeven>0 && preferences.ExpenseUpcoming)parts.Add($"{withinSeven} vence(m) em 4–7 dias");
                if(undated>0 && preferences.ExpenseUndated)parts.Add($"{undated} sem vencimento informado");
            }
            // Receipts share the same dispatch and per-device timeslot claim with expenses.
            // Only forecast dates matter; confirmed receipt is never counted.
            var revenuePending=await db.Revenues.AsNoTracking()
                .Where(x=>x.UserId==userId && !x.Received && x.ExpectedReceiptDate!=null)
                .Select(x=>x.ExpectedReceiptDate)
                .ToListAsync(ct);
            var revenueLate=revenuePending.Count(x=>x!.Value.Date<today);
            var revenueToday=revenuePending.Count(x=>x!.Value.Date==today);
            var revenueTomorrow=revenuePending.Count(x=>x!.Value.Date==today.AddDays(1));
            var revenueWeek=revenuePending.Count(x=>x!.Value.Date>today.AddDays(1) && x!.Value.Date<=today.AddDays(7));
            if(preferences.RevenuePending && revenueLate>0 && slot is 8 or 15)parts.Add($"{revenueLate} recebimento(s) atrasado(s)");
            if(preferences.RevenuePending && revenueToday>0 && slot is 8 or 12 or 18)parts.Add($"{revenueToday} recebimento(s) previsto(s) hoje");
            if(preferences.RevenuePending && revenueTomorrow>0 && slot is 8 or 18)parts.Add($"{revenueTomorrow} previsto(s) amanhã");
            if(preferences.RevenuePending && revenueWeek>0 && slot==8)parts.Add($"{revenueWeek} recebimento(s) nos próximos 7 dias");
            if(parts.Count==0)continue;
            var title=(preferences.ExpenseOverdue&&overdue>0) || (preferences.ExpenseToday&&dueToday>0) || (preferences.RevenuePending&&revenueLate>0)
                ?"ATLAS Business — Seu financeiro precisa de atenção":"ATLAS Business — Próximos compromissos";
            var body=string.Join("; ",parts)+". Confira sua Central de Notificações.";
            foreach(var device in devices.Where(x=>x.UserId==userId))
            {
                ct.ThrowIfCancellationRequested();
                // Atomic SQL claim avoids duplicates across scheduled retries
                // and prevents older, delayed windows from overwriting newer ones.
                var claimed=await db.PushDevices.Where(x=>x.Id==device.Id && x.Active &&
                    (x.LastNotifiedDay==null || x.LastNotifiedDay<today ||
                     (x.LastNotifiedDay==today && (x.LastNotifiedSlot==null || x.LastNotifiedSlot<slot))))
                    .ExecuteUpdateAsync(set=>set
                        .SetProperty(x=>x.LastNotifiedDay,(DateTime?)today)
                        .SetProperty(x=>x.LastNotifiedSlot,(int?)slot)
                        .SetProperty(x=>x.LastNotifiedUtc,(DateTime?)null)
                        .SetProperty(x=>x.LastAttemptUtc,(DateTime?)DateTime.UtcNow),ct);
                if(claimed==0)continue;
                try {
                    var payload=JsonSerializer.Serialize(new {
                        title,body,url="/Notifications",
                        tag=$"atlas-reminder-{today:yyyyMMdd}-{slot}",
                        receipt=new { deviceId=device.Id, day=today.ToString("yyyy-MM-dd"), slot,
                            token=ReceiptToken(device.Id,today,slot) }
                    });
                    await client.SendNotificationAsync(
                        new PushSubscription(device.Endpoint,device.P256dh,device.Auth),
                        payload,vapid,ct);
                    await db.PushDevices.Where(x=>x.Id==device.Id)
                        .ExecuteUpdateAsync(set=>set
                            .SetProperty(x=>x.LastNotifiedUtc,(DateTime?)DateTime.UtcNow)
                            .SetProperty(x=>x.LastFailureReason,(string?)null),ct);
                    sent++;
                } catch(WebPushException e) {
                    if((int)e.StatusCode is 404 or 410) {
                        await db.PushDevices.Where(x=>x.Id==device.Id)
                            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Active,false),ct);
                    } else {
                        await ReleaseClaim(device.Id,today,slot,ct);
                    }
                    await db.PushDevices.Where(x=>x.Id==device.Id).ExecuteUpdateAsync(set=>set
                        .SetProperty(x=>x.LastFailureUtc,(DateTime?)DateTime.UtcNow)
                        .SetProperty(x=>x.LastFailureReason,"HTTP "+(int)e.StatusCode),ct);
                    logger.LogWarning("ATLAS push delivery failed (status {Status}) for device {Id}",(int)e.StatusCode,device.Id);
                } catch(Exception e) {
                    await ReleaseClaim(device.Id,today,slot,ct);
                    await db.PushDevices.Where(x=>x.Id==device.Id).ExecuteUpdateAsync(set=>set
                        .SetProperty(x=>x.LastFailureUtc,(DateTime?)DateTime.UtcNow)
                        .SetProperty(x=>x.LastFailureReason,"Falha de comunicação"),ct);
                    logger.LogError(e,"ATLAS push delivery failed for device {Id}",device.Id);
                }
            }
        }
        logger.LogInformation("ATLAS push slot {Slot} date {Day}: {Sent} notification(s) accepted by push providers.",
            slot,today,sent);
        return sent;
    }

    // Explicit user-initiated test; it does not consume any scheduled reminder slot.
    public async Task<string> TestDeviceAsync(string userId,string endpoint,CancellationToken ct) {
        if(!IsConfigured)return "Notificações não configuradas no servidor.";
        if(!(await center.PreferencesAsync(userId,ct)).PushEnabled)
            return "Notificações push desativadas nas suas preferências.";
        var hash=HashEndpoint(endpoint);
        var device=await db.PushDevices.AsNoTracking()
            .FirstOrDefaultAsync(x=>x.UserId==userId && x.EndpointHash==hash && x.Active,ct);
        if(device==null)return "Este dispositivo não está registrado para notificações.";
        await db.PushDevices.Where(x=>x.Id==device.Id&&x.UserId==userId).ExecuteUpdateAsync(set=>set
            .SetProperty(x=>x.LastAttemptUtc,(DateTime?)DateTime.UtcNow),ct);
        try {
            var vapid=new VapidDetails(config["ATLAS_VAPID_SUBJECT"]!,
                config["ATLAS_VAPID_PUBLIC_KEY"]!,config["ATLAS_VAPID_PRIVATE_KEY"]!);
            await new WebPushClient().SendNotificationAsync(
                new PushSubscription(device.Endpoint,device.P256dh,device.Auth),
                JsonSerializer.Serialize(new {title="ATLAS Business — Teste de notificação",
                    body="Esta notificação confirma que o dispositivo recebeu o teste.",
                    url="/Home",tag="atlas-push-test"}),vapid,ct);
            await db.PushDevices.Where(x=>x.Id==device.Id&&x.UserId==userId).ExecuteUpdateAsync(set=>set
                .SetProperty(x=>x.LastNotifiedUtc,(DateTime?)DateTime.UtcNow)
                .SetProperty(x=>x.LastFailureReason,(string?)null),ct);
            logger.LogInformation("ATLAS push manual test accepted for user {UserId}, device {DeviceId}",userId,device.Id);
            return "Envio aceito pelo provedor. Confira a notificação neste dispositivo.";
        } catch(WebPushException ex) {
            if((int)ex.StatusCode is 404 or 410)
                await db.PushDevices.Where(x=>x.Id==device.Id)
                    .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.Active,false),ct);
            await db.PushDevices.Where(x=>x.Id==device.Id&&x.UserId==userId).ExecuteUpdateAsync(set=>set
                .SetProperty(x=>x.LastFailureUtc,(DateTime?)DateTime.UtcNow)
                .SetProperty(x=>x.LastFailureReason,"HTTP "+(int)ex.StatusCode),ct);
            logger.LogWarning(ex,"ATLAS push manual test rejected for device {DeviceId}",device.Id);
            return $"Provedor recusou a notificação (HTTP {(int)ex.StatusCode}).";
        } catch(Exception ex) {
            await db.PushDevices.Where(x=>x.Id==device.Id&&x.UserId==userId).ExecuteUpdateAsync(set=>set
                .SetProperty(x=>x.LastFailureUtc,(DateTime?)DateTime.UtcNow)
                .SetProperty(x=>x.LastFailureReason,"Falha de comunicação"),ct);
            logger.LogError(ex,"ATLAS push manual test failed for device {DeviceId}",device.Id);
            return "Falha no envio; consulte os logs da hospedagem.";
        }
    }

    private Task<int> ReleaseClaim(long id,DateTime today,int slot,CancellationToken ct) =>
        db.PushDevices.Where(x=>x.Id==id && x.LastNotifiedDay==today &&
            x.LastNotifiedSlot==slot && x.LastNotifiedUtc==null)
            .ExecuteUpdateAsync(set=>set
                .SetProperty(x=>x.LastNotifiedDay,(DateTime?)null)
                .SetProperty(x=>x.LastNotifiedSlot,(int?)null),ct);
}
