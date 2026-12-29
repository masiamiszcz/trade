using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TradingPlatform.Data.Context;

#nullable disable

namespace TradingPlatform.Data.Migrations
{
    [DbContext(typeof(TradingPlatformDbContext))]
    [Migration("20261228120000_SeedCfdInstrumentSpecifications")]
    public partial class SeedCfdInstrumentSpecifications : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (
                    SELECT 1
                    FROM Instruments
                    WHERE Id = 'CCCCCCCC-CCCC-CCCC-CCCC-CCCCCCCCCCCC'
                      AND Symbol = 'BTCUSDT'
                      AND Type = 3
                )
                AND NOT EXISTS (
                    SELECT 1
                    FROM CfdInstrumentSpecifications
                    WHERE InstrumentId = 'CCCCCCCC-CCCC-CCCC-CCCC-CCCCCCCCCCCC'
                )
                BEGIN
                    INSERT INTO CfdInstrumentSpecifications
                        (InstrumentId, ContractSize, MinimumLeverage, MaximumLeverage, IsTradingEnabled)
                    VALUES
                        ('CCCCCCCC-CCCC-CCCC-CCCC-CCCCCCCCCCCC', 1, 1, 20, 1);
                END;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM CfdInstrumentSpecifications
                WHERE InstrumentId = 'CCCCCCCC-CCCC-CCCC-CCCC-CCCCCCCCCCCC';
                """);
        }
    }
}
