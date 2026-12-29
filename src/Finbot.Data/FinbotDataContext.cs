namespace Finbot.Data;
using Finbot.Data.Models;
using Microsoft.EntityFrameworkCore;

public sealed class FinbotDataContext(DbContextOptions<FinbotDataContext> options) : DbContext(options)
{
    public DbSet<Position> Positions { get; set; }

    public DbSet<Portfolio> Portfolios { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var portfolios = modelBuilder.Entity<Portfolio>();
        portfolios.Property(p => p.DiscordUserId).IsRequired();
        portfolios.HasIndex(p => p.DiscordUserId).IsUnique();
        portfolios.ToTable(t => t.HasCheckConstraint("CK_Portfolios_User",
            "length(DiscordUserId) > 0 AND DiscordUserId NOT GLOB '*[^0-9]*' AND DiscordUserId NOT GLOB '0?*'"));

        var positions = modelBuilder.Entity<Position>();
        positions.Property(p => p.Symbol).IsRequired();
        positions.HasIndex(p => new { p.PortfolioId, p.SecurityType, p.Symbol }).IsUnique();
        positions.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Positions_SecurityType", "SecurityType IN (0, 1)");
            t.HasCheckConstraint("CK_Positions_Symbol",
                "length(Symbol) > 0 AND Symbol = upper(Symbol) AND Symbol NOT GLOB '*[^!-~]*'");
        });
    }
}
