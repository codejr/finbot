namespace Finbot.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

// Scaffolding migrations does not require a bot token or an existing account database.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<FinbotDataContext>
{
    public FinbotDataContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FinbotDataContext>().UseSqlite().Options);
}
