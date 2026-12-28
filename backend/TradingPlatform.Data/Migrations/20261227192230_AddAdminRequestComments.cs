using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminRequestComments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdminRequestComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdminRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminRequestComments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminRequestComments_AdminRequests_AdminRequestId",
                        column: x => x.AdminRequestId,
                        principalTable: "AdminRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AdminRequestComments_Users_AuthorAdminId",
                        column: x => x.AuthorAdminId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminRequestComments_AuthorAdminId",
                table: "AdminRequestComments",
                column: "AuthorAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRequestComments_Request_CreatedAt_Id",
                table: "AdminRequestComments",
                columns: new[] { "AdminRequestId", "CreatedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminRequestComments");
        }
    }
}
