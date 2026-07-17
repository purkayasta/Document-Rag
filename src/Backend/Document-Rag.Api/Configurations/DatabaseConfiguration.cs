using Microsoft.EntityFrameworkCore;
using Document_Rag.Services.Infrastructure;

namespace Document_Rag.Api.Configurations;

public static class DatabaseConfiguration
{
    public static async Task MigrateDatabaseAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("MigrateDbOnStart"))
            return;

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }
}
