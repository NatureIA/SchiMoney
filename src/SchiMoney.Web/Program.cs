using System.Globalization;
using Atlas.Data;
using Atlas.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using SchiMoney.Web.Data;
using SchiMoney.Web.Models;
using SchiMoney.Web.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' não configurada.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));

builder.Services.AddDbContext<FinanceDbContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/conta/entrar";
    options.AccessDeniedPath = "/conta/entrar";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddDataProtection();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<RecurringService>();
builder.Services.AddScoped<FinancialService>();
builder.Services.AddScoped<AtlasLocalQueryService>();
builder.Services.AddScoped<ChatExpenseService>();
builder.Services.AddScoped<ChatManagementService>();
builder.Services.AddScoped<NotificationCenterService>();
builder.Services.AddScoped<PushReminderService>();
builder.Services.AddScoped<LegacySchiMoneyImporter>();

// Serviços legados permanecem registrados para preservar compatibilidade dos dados e rotas antigas.
builder.Services.AddScoped<BarbershopRecurringSaleService>();
builder.Services.AddScoped<BarbershopRecurringExpenseService>();

builder.Services.AddAtlasAvailabilityGuards(builder.Configuration);
builder.Services.AddControllersWithViews(options =>
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();

var culture = new CultureInfo("pt-BR");
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

if (!app.Environment.IsDevelopment())
{
    if (string.IsNullOrWhiteSpace(app.Configuration["SCHIMONEY_ADMIN_EMAIL"]) ||
        string.IsNullOrWhiteSpace(app.Configuration["SCHIMONEY_ADMIN_PASSWORD"]))
        throw new InvalidOperationException("Configure SCHIMONEY_ADMIN_EMAIL e SCHIMONEY_ADMIN_PASSWORD no ambiente de produção.");

    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps)
    {
        var host = context.Request.Host;
        var target = $"https://{host}{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
        context.Response.Redirect(target, permanent: true);
        return;
    }
    await next();
});

app.UseHttpsRedirection();

var staticContentTypes = new FileExtensionContentTypeProvider();
staticContentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = staticContentTypes,
    OnPrepareResponse = context =>
    {
        var path = context.Context.Request.Path.Value ?? "";
        if (path.EndsWith("manifest.webmanifest", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("service-worker.js", StringComparison.OrdinalIgnoreCase))
            context.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    }
});

app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
// Preserve Identity login/owner IDs; the display name is separate from the email and refreshed for existing sessions.
app.Use(async (context, next) => {
    if (context.User.Identity is System.Security.Claims.ClaimsIdentity identity && identity.IsAuthenticated) {
        var users = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.GetUserAsync(context.User);
        if (user is not null) {
            var display = user.DisplayName?.Trim();
            if (string.IsNullOrWhiteSpace(display) || string.Equals(display, user.Email, StringComparison.OrdinalIgnoreCase) || display.Contains("@")) display = "Usuário";
            foreach (var claim in identity.FindAll("atlas_display_name").ToArray()) identity.RemoveClaim(claim);
            identity.AddClaim(new System.Security.Claims.Claim("atlas_display_name", display));
            foreach (var claim in identity.FindAll("atlas_business_enabled").ToArray()) identity.RemoveClaim(claim);
            if (user.BusinessEnabled) identity.AddClaim(new System.Security.Claims.Claim("atlas_business_enabled", "true"));
        }
    }
    await next();
});
app.UseAuthorization();
// Temporarily disable financial goals in ATLAS Business without deleting any data.
app.Use(async (context, next) => {
    if (string.Equals(context.GetRouteValue("controller")?.ToString(), "Goals", StringComparison.OrdinalIgnoreCase)) {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
// Retire duplicate write paths after the historical Business import. All current
// professional transactions use the same ATLAS ledger; original rows stay intact.
app.Use(async (context, next) => {
    if (string.Equals(context.GetRouteValue("area")?.ToString(), "Barbershop", StringComparison.OrdinalIgnoreCase)
        && context.User.Identity?.IsAuthenticated == true) {
        if (!context.User.HasClaim("atlas_business_enabled","true")) { context.Response.StatusCode=403; return; }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) {
            context.Response.StatusCode=409;
            await context.Response.WriteAsync("Use o módulo Business atual para registrar ou alterar movimentações.");
            return;
        }
        var controller=context.GetRouteValue("controller")?.ToString();
        var action=context.GetRouteValue("action")?.ToString();
        var target=controller switch {
            "Sales" => action=="Create"?"/Revenue/Create":"/Revenue",
            "Expenses" => action=="Create"?"/Expenses/Create":"/Expenses",
            "Services" => "/Items",
            "Goals" => "/Goals",
            "Reports" => "/Reports",
            _ => "/"
        };
        // Old record IDs are not valid identifiers in the new ledger.
        context.Response.Redirect(target);
        return;
    }
    await next();
});

string? atlasStartupIssue = null;

app.MapGet("/health", async (IServiceProvider services) =>
{
    try
    {
        if (!string.IsNullOrWhiteSpace(atlasStartupIssue))
            return Results.Json(new
            {
                status = "degraded",
                application = "ATLAS Business",
                database = "unknown",
                schema = "atlas-startup-error",
                issue = atlasStartupIssue
            }, statusCode: 503);

        using var healthScope = services.CreateScope();
        var legacy = healthScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var finance = healthScope.ServiceProvider.GetRequiredService<FinanceDbContext>();

        if (!await legacy.Database.CanConnectAsync() || !await finance.Database.CanConnectAsync())
            return Results.Json(new { status = "unhealthy", database = "unreachable" }, statusCode: 503);

        await finance.Revenues.AsNoTracking().AnyAsync();
        await finance.Expenses.AsNoTracking().AnyAsync();
        await finance.RevenueSeries.AsNoTracking().AnyAsync();
        await finance.ExpenseSeries.AsNoTracking().AnyAsync();

        return Results.Ok(new
        {
            status = "healthy",
            application = "ATLAS Business",
            repository = "SchiMoney",
            database = "connected",
            schema = "ready",
            utc = DateTime.UtcNow
        });
    }
    catch (Exception ex)
    {
        return Results.Json(new
        {
            status = "unhealthy",
            database = "error",
            schema = "health-resolution-error",
            issue = $"{ex.GetType().Name}: {ex.Message}"
        }, statusCode: 503);
    }
});

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await DbInitializer.InitializeAsync(app.Services, app.Configuration);

try
{
    using var scope = app.Services.CreateScope();
    var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
    await AtlasSchema.EnsureAsync(finance);
    await scope.ServiceProvider.GetRequiredService<LegacySchiMoneyImporter>().ImportAsync();
}
catch (Exception ex)
{
    atlasStartupIssue = $"{ex.GetType().Name}: {ex.Message}";
    app.Logger.LogCritical(ex, "Falha ao preparar o núcleo ATLAS Business. O processo continuará ativo para diagnóstico.");
}

app.Run();
