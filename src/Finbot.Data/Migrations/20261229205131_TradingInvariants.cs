using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finbot.Data.Migrations;

/// <inheritdoc />
public partial class TradingInvariants : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Check the old rows before SQLite rebuilds either table. An ambiguous account or
        // holding needs an operator's decision, never an automatic deletion or merge.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE FinbotIdentityCheck (
                Conflicts INTEGER CONSTRAINT "Invalid or conflicting portfolio or position keys. See docs/trading.md" CHECK (Conflicts = 0)
            );
            INSERT INTO FinbotIdentityCheck
            SELECT EXISTS (
                SELECT trim(DiscordUserId) AS UserId FROM Portfolios
                GROUP BY UserId
                HAVING count(*) > 1 OR UserId IS NULL OR UserId = ''
                    OR UserId GLOB '*[^0-9]*' OR UserId GLOB '0?*'
            ) OR EXISTS (
                SELECT upper(trim(Symbol, char(9,10,11,12,13,32))) AS Ticker FROM Positions
                GROUP BY PortfolioId, SecurityType, Ticker
                HAVING count(*) > 1 OR Ticker IS NULL OR Ticker = ''
                    OR Ticker GLOB '*[^!-~]*' OR SecurityType NOT IN (0, 1)
            );
            DROP TABLE FinbotIdentityCheck;

            UPDATE Portfolios SET DiscordUserId = trim(DiscordUserId);
            UPDATE Positions SET Symbol = upper(trim(Symbol, char(9,10,11,12,13,32)));
            """);

        migrationBuilder.DropIndex(
            name: "IX_Positions_PortfolioId",
            table: "Positions");

        migrationBuilder.AlterColumn<string>(
            name: "Symbol",
            table: "Positions",
            type: "TEXT",
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.AlterColumn<decimal>(
            name: "LatestPrice",
            table: "Positions",
            type: "TEXT",
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<string>(
            name: "DiscordUserId",
            table: "Portfolios",
            type: "TEXT",
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Positions_PortfolioId_SecurityType_Symbol",
            table: "Positions",
            columns: ["PortfolioId", "SecurityType", "Symbol"],
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Positions_SecurityType",
            table: "Positions",
            sql: "SecurityType IN (0, 1)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Positions_Symbol",
            table: "Positions",
            sql: "length(Symbol) > 0 AND Symbol = upper(Symbol) AND Symbol NOT GLOB '*[^!-~]*'");

        migrationBuilder.CreateIndex(
            name: "IX_Portfolios_DiscordUserId",
            table: "Portfolios",
            column: "DiscordUserId",
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Portfolios_User",
            table: "Portfolios",
            sql: "length(DiscordUserId) > 0 AND DiscordUserId NOT GLOB '*[^0-9]*' AND DiscordUserId NOT GLOB '0?*'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Positions_PortfolioId_SecurityType_Symbol",
            table: "Positions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Positions_SecurityType",
            table: "Positions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Positions_Symbol",
            table: "Positions");

        migrationBuilder.DropIndex(
            name: "IX_Portfolios_DiscordUserId",
            table: "Portfolios");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Portfolios_User",
            table: "Portfolios");

        migrationBuilder.AlterColumn<string>(
            name: "Symbol",
            table: "Positions",
            type: "TEXT",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<decimal>(
            name: "LatestPrice",
            table: "Positions",
            type: "TEXT",
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "DiscordUserId",
            table: "Portfolios",
            type: "TEXT",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "TEXT");

        migrationBuilder.CreateIndex(
            name: "IX_Positions_PortfolioId",
            table: "Positions",
            column: "PortfolioId");
    }
}
