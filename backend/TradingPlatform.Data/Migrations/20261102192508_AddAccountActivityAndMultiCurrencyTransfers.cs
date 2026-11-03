using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountActivityAndMultiCurrencyTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Accounts_OneSubaccountPerPillar",
                table: "Accounts");

            migrationBuilder.AddColumn<decimal>(
                name: "DestinationAmount",
                table: "AccountTransfers",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DestinationCurrency",
                table: "AccountTransfers",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                table: "AccountTransfers",
                type: "decimal(18,8)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountActivities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActivityType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    InstrumentSymbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ReferenceType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountActivities", x => x.Id);
                    table.CheckConstraint("CK_AccountActivities_Balance_NonNegative", "[BalanceAfter] >= 0");
                    table.ForeignKey(
                        name: "FK_AccountActivities_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountActivities_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO [AccountActivities]
                    ([Id], [UserId], [AccountId], [ActivityType], [Description], [Amount], [Currency],
                     [BalanceAfter], [ReferenceType], [ReferenceId], [CreatedAtUtc])
                SELECT NEWID(), [UserId], [Id], N'OpeningBalance',
                       N'Saldo otwarcia historii — stan rachunku w chwili wdrożenia',
                       [AvailableBalance], [Currency], [AvailableBalance],
                       N'AccountSnapshot', [Id], SYSDATETIMEOFFSET()
                FROM [Accounts]
                WHERE [AvailableBalance] > 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_SubaccountsByUserPillar",
                table: "Accounts",
                columns: new[] { "UserId", "Pillar", "ParentAccountId" },
                filter: "[AccountType] = 2 AND [ParentAccountId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountActivities_Account_CreatedAtUtc",
                table: "AccountActivities",
                columns: new[] { "AccountId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountActivities_Reference_Account_Type",
                table: "AccountActivities",
                columns: new[] { "ReferenceType", "ReferenceId", "AccountId", "ActivityType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountActivities_User_CreatedAtUtc",
                table: "AccountActivities",
                columns: new[] { "UserId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountActivities");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_SubaccountsByUserPillar",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "DestinationAmount",
                table: "AccountTransfers");

            migrationBuilder.DropColumn(
                name: "DestinationCurrency",
                table: "AccountTransfers");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                table: "AccountTransfers");

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OneSubaccountPerPillar",
                table: "Accounts",
                columns: new[] { "UserId", "Pillar", "ParentAccountId" },
                unique: true,
                filter: "[AccountType] = 2 AND [ParentAccountId] IS NOT NULL");
        }
    }
}
