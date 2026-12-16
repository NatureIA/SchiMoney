using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SchiMoney.Web.Models;

namespace SchiMoney.Web.Data;

public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.EnsureCreatedAsync();
        await SchemaBootstrapper.EnsureAsync(db);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = configuration["SCHIMONEY_ADMIN_EMAIL"] ?? "admin@schimoney.local";
        var password = configuration["SCHIMONEY_ADMIN_PASSWORD"] ?? "ChangeMe!12345";

        var configuredName = configuration["SCHIMONEY_ADMIN_NAME"]?.Trim();
        var businessName = string.IsNullOrWhiteSpace(configuredName) || configuredName.Equals("Administrador", StringComparison.OrdinalIgnoreCase) || configuredName.Contains('@') ? "Renato" : configuredName;
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = businessName,
                CreatedAtUtc = DateTime.UtcNow,
                BusinessEnabled = true
            };

            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
                throw new InvalidOperationException("Não foi possível criar o usuário administrador: " +
                    string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        // Existing configured account is the designated Business account. Preserve its ID, email and password.
        var update = false;
        if (!user.BusinessEnabled) { user.BusinessEnabled = true; update = true; }
        if (string.IsNullOrWhiteSpace(user.DisplayName) || user.DisplayName == "Administrador" || user.DisplayName.Contains('@'))
        {
            user.DisplayName = businessName;
            update = true;
        }
        if (update)
        {
            var result = await userManager.UpdateAsync(user);
            if (!result.Succeeded) throw new InvalidOperationException("Não foi possível habilitar o módulo Business.");
        }

        if (!await db.BarbershopServices.AnyAsync(x => x.UserId == user.Id))
        {
            db.BarbershopServices.AddRange(
                new BarbershopService { UserId = user.Id, Name = "Corte", Price = 0.01m },
                new BarbershopService { UserId = user.Id, Name = "Barba", Price = 0.01m },
                new BarbershopService { UserId = user.Id, Name = "Corte + Barba", Price = 0.01m }
            );
            await db.SaveChangesAsync();
        }
    }
}
