using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCfdTradingPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CfdInstrumentSpecifications",
                columns: table => new
                {
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractSize = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    MinimumLeverage = table.Column<decimal>(type: "decimal(9,2)", nullable: false),
                    MaximumLeverage = table.Column<decimal>(type: "decimal(9,2)", nullable: false),
                    IsTradingEnabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CfdInstrumentSpecifications", x => x.InstrumentId);
                    table.CheckConstraint("CK_CfdInstrumentSpecifications_ContractSize_Positive", "[ContractSize] > 0");
                    table.CheckConstraint("CK_CfdInstrumentSpecifications_Leverage_Range", "[MinimumLeverage] >= 1 AND [MaximumLeverage] >= [MinimumLeverage]");
                    table.ForeignKey(
                        name: "FK_CfdInstrumentSpecifications_Instruments_InstrumentId",
                        column: x => x.InstrumentId,
                        principalTable: "Instruments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CfdPositions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    ContractSize = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    Leverage = table.Column<decimal>(type: "decimal(9,2)", nullable: false),
                    EntryPrice = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    NotionalValue = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    InitialMargin = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    ReservedMargin = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    QuoteCurrency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    AccountCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    QuoteToAccountRateAtOpen = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    OpenedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosePrice = table.Column<decimal>(type: "decimal(18,8)", nullable: true),
                    RealizedPnl = table.Column<decimal>(type: "decimal(18,8)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CfdPositions", x => x.Id);
                    table.CheckConstraint("CK_CfdPositions_Closure_Fields", "([Status] = 1 AND [ClosedAtUtc] IS NULL AND [ClosePrice] IS NULL AND [RealizedPnl] IS NULL) OR ([Status] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosePrice] IS NOT NULL AND [RealizedPnl] IS NOT NULL)");
                    table.CheckConstraint("CK_CfdPositions_ContractSize_Positive", "[ContractSize] > 0");
                    table.CheckConstraint("CK_CfdPositions_FinancialValues", "[NotionalValue] > 0 AND [InitialMargin] >= 0 AND [ReservedMargin] >= 0 AND [QuoteToAccountRateAtOpen] > 0");
                    table.CheckConstraint("CK_CfdPositions_Leverage_Positive", "[Leverage] >= 1");
                    table.CheckConstraint("CK_CfdPositions_Prices_Positive", "[EntryPrice] > 0 AND ([ClosePrice] IS NULL OR [ClosePrice] > 0)");
                    table.CheckConstraint("CK_CfdPositions_Quantity_Positive", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_CfdPositions_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CfdPositions_Instruments_InstrumentId",
                        column: x => x.InstrumentId,
                        principalTable: "Instruments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CfdPositions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CfdTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    ExecutionPrice = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    Leverage = table.Column<decimal>(type: "decimal(9,2)", nullable: false),
                    NotionalValue = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    MarginAmount = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    RealizedPnl = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    QuoteCurrency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    QuoteToAccountRate = table.Column<decimal>(type: "decimal(18,8)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CfdTransactions", x => x.Id);
                    table.CheckConstraint("CK_CfdTransactions_ExecutionPrice_Positive", "[ExecutionPrice] > 0");
                    table.CheckConstraint("CK_CfdTransactions_FinancialValues_NonNegative", "[NotionalValue] >= 0 AND [MarginAmount] >= 0 AND [QuoteToAccountRate] > 0");
                    table.CheckConstraint("CK_CfdTransactions_Leverage_Positive", "[Leverage] >= 1");
                    table.CheckConstraint("CK_CfdTransactions_Quantity_Positive", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_CfdTransactions_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CfdTransactions_CfdPositions_PositionId",
                        column: x => x.PositionId,
                        principalTable: "CfdPositions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CfdTransactions_Instruments_InstrumentId",
                        column: x => x.InstrumentId,
                        principalTable: "Instruments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CfdTransactions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CfdPositions_Account_Status_OpenedAtUtc",
                table: "CfdPositions",
                columns: new[] { "AccountId", "Status", "OpenedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CfdPositions_InstrumentId",
                table: "CfdPositions",
                column: "InstrumentId");

            migrationBuilder.CreateIndex(
                name: "IX_CfdPositions_User_Symbol_Status",
                table: "CfdPositions",
                columns: new[] { "UserId", "Symbol", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CfdTransactions_Account_CreatedAtUtc",
                table: "CfdTransactions",
                columns: new[] { "AccountId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CfdTransactions_InstrumentId",
                table: "CfdTransactions",
                column: "InstrumentId");

            migrationBuilder.CreateIndex(
                name: "IX_CfdTransactions_PositionId",
                table: "CfdTransactions",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_CfdTransactions_User_Symbol_CreatedAtUtc",
                table: "CfdTransactions",
                columns: new[] { "UserId", "Symbol", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CfdInstrumentSpecifications");

            migrationBuilder.DropTable(
                name: "CfdTransactions");

            migrationBuilder.DropTable(
                name: "CfdPositions");
        }
    }
}
