using System.Security.Claims;
using Atlas.Data;
using Atlas.Domain;

namespace Atlas.Services;

public sealed class CurrentUser(IHttpContextAccessor http)
{
    public string Id => http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new UnauthorizedAccessException("Sessão inválida");
    public string Name => http.HttpContext?.User.FindFirstValue("atlas_display_name") ?? "Usuário";
}

public sealed class AuditService(FinanceDbContext db, CurrentUser user)
{
    public void Add(string action, string entity, object id, object? details = null)
    {
        db.Audits.Add(new AuditLog
        {
            UserId = user.Id,
            Action = action,
            Entity = entity,
            EntityId = id.ToString() ?? "",
            Details = details is null ? null : System.Text.Json.JsonSerializer.Serialize(details),
            CreatedAt = DateTime.UtcNow
        });
    }
}
