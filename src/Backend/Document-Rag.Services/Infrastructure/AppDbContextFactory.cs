using Microsoft.EntityFrameworkCore.Design;

namespace Document_Rag.Services.Infrastructure;

public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(args.FirstOrDefault());
}
