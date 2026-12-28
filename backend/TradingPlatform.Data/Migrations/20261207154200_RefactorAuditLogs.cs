using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorAuditLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
SELECT * INTO #LegacyAdminRegistrationLogs FROM AdminRegistrationLogs;
SELECT * INTO #LegacyAdminAuditLogs FROM AdminAuditLogs;
SELECT * INTO #LegacyAuditLogs FROM AuditLogs;
");

            migrationBuilder.DropForeignKey(
                name: "FK_AdminAuditLogs_Users_AdminId",
                table: "AdminAuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_Users_AdminId",
                table: "AuditLogs");

            migrationBuilder.DropTable(
                name: "AdminRegistrationLogs");

            migrationBuilder.RenameColumn(
                name: "AdminId",
                table: "AuditLogs",
                newName: "UserId");

            migrationBuilder.RenameIndex(
                name: "IX_AuditLog_AdminId_CreatedAtUtc",
                table: "AuditLogs",
                newName: "IX_AuditLog_UserId_CreatedAtUtc");

            migrationBuilder.RenameIndex(
                name: "IX_AuditLog_AdminId",
                table: "AuditLogs",
                newName: "IX_AuditLog_UserId");

            migrationBuilder.AlterColumn<string>(
                name: "IpAddress",
                table: "AuditLogs",
                type: "nvarchar(45)",
                maxLength: 45,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(45)",
                oldMaxLength: 45);

            migrationBuilder.AddColumn<string>(
                name: "ErrorCode",
                table: "AuditLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Outcome",
                table: "AuditLogs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProcessId",
                table: "AuditLogs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UserAgent",
                table: "AuditLogs",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Details",
                table: "AdminAuditLogs",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_Action",
                table: "AdminAuditLogs");

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "AdminAuditLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<string>(
                name: "ErrorCode",
                table: "AdminAuditLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Outcome",
                table: "AdminAuditLogs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "AdminAuditLogs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TargetId",
                table: "AdminAuditLogs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetType",
                table: "AdminAuditLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RegistrationsLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProcessId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectIdentifierHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    IpAddress = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true),
                    UserAgent = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Details = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationsLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegistrationsLogs_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_RequestId",
                table: "AdminAuditLogs",
                column: "RequestId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_TargetType_TargetId",
                table: "AdminAuditLogs",
                columns: new[] { "TargetType", "TargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationsLogs_CreatedAt",
                table: "RegistrationsLogs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationsLogs_ProcessId",
                table: "RegistrationsLogs",
                column: "ProcessId");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationsLogs_SubjectIdentifierHash",
                table: "RegistrationsLogs",
                column: "SubjectIdentifierHash");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationsLogs_UserId",
                table: "RegistrationsLogs",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_AdminAuditLogs_Users_AdminId",
                table: "AdminAuditLogs",
                column: "AdminId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLogs_Users_UserId",
                table: "AuditLogs",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(@"
INSERT INTO AdminAuditLogs
    (Id, AdminId, Action, Outcome, TargetType, TargetId, RequestId, ErrorCode, IpAddress, UserAgent, CreatedAt, Details)
SELECT
    legacy.Id,
    legacy.AdminId,
    N'InvitationGenerated',
    1,
    N'AdminInvitation',
    NULL,
    NULL,
    NULL,
    legacy.IpAddress,
    legacy.UserAgent,
    legacy.CreatedAt,
    legacy.Details
FROM #LegacyAdminRegistrationLogs legacy
INNER JOIN Admins adminRow ON adminRow.UserId = legacy.AdminId
WHERE legacy.Action = 1
  AND NOT EXISTS (
      SELECT 1
      FROM #LegacyAdminAuditLogs existing
      WHERE existing.AdminId = legacy.AdminId
        AND existing.Action = 9
        AND ABS(DATEDIFF(SECOND, existing.CreatedAt, legacy.CreatedAt)) <= 30
  );

INSERT INTO RegistrationsLogs
    (Id, UserId, ProcessId, SubjectIdentifierHash, Email, Action, Outcome, IpAddress, UserAgent, ErrorCode, ErrorMessage, CreatedAt, Details)
SELECT
    legacy.Id,
    CASE WHEN userRow.Id IS NULL THEN NULL ELSE legacy.AdminId END,
    NEWID(),
    CASE
        WHEN NULLIF(LTRIM(RTRIM(legacy.Email)), '') IS NULL THEN NULL
        ELSE LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', UPPER(LTRIM(RTRIM(legacy.Email)))), 2))
    END,
    legacy.Email,
    CASE legacy.Action
        WHEN 2 THEN N'RegistrationStarted'
        WHEN 3 THEN N'RegistrationCompleted'
        WHEN 4 THEN N'TwoFactorSetupStarted'
        WHEN 5 THEN N'TwoFactorSetupCompleted'
        WHEN 6 THEN N'RegistrationFailed'
        WHEN 7 THEN N'InvitationUsed'
        ELSE CONCAT(N'LegacyRegistrationAction_', CONVERT(varchar(20), legacy.Action))
    END,
    CASE legacy.Status WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 ELSE 4 END,
    legacy.IpAddress,
    legacy.UserAgent,
    NULL,
    legacy.ErrorMessage,
    legacy.CreatedAt,
    CONCAT(COALESCE(legacy.Details, ''), ' | legacyStatus=', CONVERT(varchar(20), legacy.Status))
FROM #LegacyAdminRegistrationLogs legacy
LEFT JOIN Users userRow ON userRow.Id = legacy.AdminId
WHERE legacy.Action <> 1
   OR NOT EXISTS (
       SELECT 1
       FROM Admins adminRow
       WHERE adminRow.UserId = legacy.AdminId
   );

UPDATE AdminAuditLogs
SET Action = CASE Action
    WHEN N'1' THEN N'LoginSuccess'
    WHEN N'2' THEN N'LoginFailed'
    WHEN N'3' THEN N'TwoFactorVerifySuccess'
    WHEN N'4' THEN N'TwoFactorVerifyFailed'
    WHEN N'5' THEN N'TwoFactorEnabled'
    WHEN N'6' THEN N'TwoFactorDisabled'
    WHEN N'7' THEN N'BackupCodeUsed'
    WHEN N'8' THEN N'BackupCodesRegenerated'
    WHEN N'9' THEN N'InvitationGenerated'
    WHEN N'10' THEN N'LogoutSuccess'
    WHEN N'11' THEN N'SensitiveOperationPerformed'
    WHEN N'12' THEN N'SuspiciousActivityDetected'
    WHEN N'13' THEN N'AccountLocked'
    ELSE CONCAT(N'LegacyAdminAction_', Action)
END;

UPDATE AdminAuditLogs
SET Outcome = CASE
    WHEN Action IN (N'LoginFailed', N'TwoFactorVerifyFailed') THEN 2
    ELSE 1
END;

INSERT INTO RegistrationsLogs
    (Id, UserId, ProcessId, SubjectIdentifierHash, Email, Action, Outcome, IpAddress, UserAgent, ErrorCode, ErrorMessage, CreatedAt, Details)
SELECT
    legacy.Id,
    legacy.AdminId,
    NEWID(),
    NULL,
    '',
    legacyAction.Action,
    CASE WHEN legacyAction.Action IN (N'LoginFailed', N'TwoFactorVerifyFailed') THEN 2 ELSE 1 END,
    legacy.IpAddress,
    legacy.UserAgent,
    CASE WHEN legacyAction.Action IN (N'LoginFailed', N'TwoFactorVerifyFailed') THEN N'LEGACY_AUTH_FAILURE' ELSE NULL END,
    NULL,
    legacy.CreatedAt,
    legacy.Details
FROM #LegacyAdminAuditLogs legacy
CROSS APPLY (VALUES (CASE CONVERT(nvarchar(20), legacy.Action)
    WHEN N'1' THEN N'LoginSuccess'
    WHEN N'2' THEN N'LoginFailed'
    WHEN N'3' THEN N'TwoFactorVerifySuccess'
    WHEN N'4' THEN N'TwoFactorVerifyFailed'
    WHEN N'7' THEN N'BackupCodeUsed'
    WHEN N'10' THEN N'LogoutSuccess'
    ELSE NULL
END)) legacyAction(Action)
WHERE legacyAction.Action IS NOT NULL;

DELETE FROM AdminAuditLogs
WHERE Action IN
    (N'LoginSuccess', N'LoginFailed', N'TwoFactorVerifySuccess',
     N'TwoFactorVerifyFailed', N'BackupCodeUsed', N'LogoutSuccess');

DELETE FROM AdminAuditLogs
WHERE Action = N'TwoFactorEnabled'
  AND Details LIKE N'%during registration%';

UPDATE AdminAuditLogs
SET Outcome = CASE
    WHEN Action LIKE N'%Failed%' OR Action LIKE N'%Rejected%' THEN 2
    ELSE 1
END;

INSERT INTO RegistrationsLogs
    (Id, UserId, ProcessId, SubjectIdentifierHash, Email, Action, Outcome, IpAddress, UserAgent, ErrorCode, ErrorMessage, CreatedAt, Details)
SELECT
    legacy.Id,
    legacy.AdminId,
    NEWID(),
    NULL,
    '',
    N'TwoFactorSetupCompleted',
    1,
    legacy.IpAddress,
    legacy.UserAgent,
    NULL,
    NULL,
    legacy.CreatedAt,
    legacy.Details
FROM #LegacyAdminAuditLogs legacy
WHERE legacy.Action = 5
  AND legacy.Details LIKE N'%during registration%';

INSERT INTO RegistrationsLogs
    (Id, UserId, ProcessId, SubjectIdentifierHash, Email, Action, Outcome, IpAddress, UserAgent, ErrorCode, ErrorMessage, CreatedAt, Details)
SELECT
    legacy.Id,
    CASE WHEN userRow.Id IS NULL THEN NULL ELSE legacy.AdminId END,
    NEWID(),
    NULL,
    '',
    legacy.Action,
    CASE WHEN legacy.Action LIKE N'%FAILED%' THEN 2 ELSE 1 END,
    legacy.IpAddress,
    NULL,
    CASE WHEN legacy.Action LIKE N'%FAILED%' THEN N'LEGACY_AUTH_FAILURE' ELSE NULL END,
    NULL,
    legacy.CreatedAtUtc,
    legacy.Details
FROM #LegacyAuditLogs legacy
LEFT JOIN Users userRow ON userRow.Id = legacy.AdminId
WHERE legacy.Action IN
    (N'USER_LOGIN_FAILED', N'USER_LOGIN_STEP1_SUCCESS', N'USER_LOGIN_SUCCESS',
     N'USER_2FA_VERIFY_FAILED', N'USER_2FA_VERIFY_SUCCESS', N'USER_LOGOUT_SUCCESS');

INSERT INTO AdminAuditLogs
    (Id, AdminId, Action, Outcome, TargetType, TargetId, RequestId, ErrorCode, IpAddress, UserAgent, CreatedAt, Details)
SELECT
    legacy.Id,
    legacy.AdminId,
    legacy.Action,
    CASE WHEN legacy.Action LIKE N'%FAILED%' OR legacy.Action LIKE N'%REJECT%' THEN 2 ELSE 1 END,
    legacy.EntityType,
    legacy.EntityId,
    CASE WHEN legacy.EntityType = N'AdminRequest' THEN legacy.EntityId ELSE NULL END,
    CASE WHEN legacy.Action LIKE N'%FAILED%' OR legacy.Action LIKE N'%REJECT%' THEN N'LEGACY_ADMIN_FAILURE' ELSE NULL END,
    legacy.IpAddress,
    NULL,
    legacy.CreatedAtUtc,
    legacy.Details
FROM #LegacyAuditLogs legacy
INNER JOIN Admins adminRow ON adminRow.UserId = legacy.AdminId
WHERE legacy.Action NOT IN
    (N'USER_LOGIN_FAILED', N'USER_LOGIN_STEP1_SUCCESS', N'USER_LOGIN_SUCCESS',
     N'USER_2FA_VERIFY_FAILED', N'USER_2FA_VERIFY_SUCCESS', N'USER_LOGOUT_SUCCESS');

UPDATE auditRow
SET Outcome = 1,
    ProcessId = auditRow.Id
FROM AuditLogs auditRow
WHERE auditRow.Action NOT IN
    (N'USER_LOGIN_FAILED', N'USER_LOGIN_STEP1_SUCCESS', N'USER_LOGIN_SUCCESS',
     N'USER_2FA_VERIFY_FAILED', N'USER_2FA_VERIFY_SUCCESS', N'USER_LOGOUT_SUCCESS')
  AND NOT EXISTS (
      SELECT 1
      FROM Admins adminRow
      WHERE adminRow.UserId = auditRow.UserId
  );

DELETE auditRow
FROM AuditLogs auditRow
WHERE auditRow.Action IN
    (N'USER_LOGIN_FAILED', N'USER_LOGIN_STEP1_SUCCESS', N'USER_LOGIN_SUCCESS',
     N'USER_2FA_VERIFY_FAILED', N'USER_2FA_VERIFY_SUCCESS', N'USER_LOGOUT_SUCCESS')
   OR EXISTS (
       SELECT 1
       FROM Admins adminRow
       WHERE adminRow.UserId = auditRow.UserId
   );

DROP TABLE #LegacyAdminRegistrationLogs;
DROP TABLE #LegacyAdminAuditLogs;
DROP TABLE #LegacyAuditLogs;
");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_Action",
                table: "AdminAuditLogs",
                column: "Action");

            migrationBuilder.AlterColumn<int>(
                name: "Outcome",
                table: "AdminAuditLogs",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "Outcome",
                table: "AuditLogs",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProcessId",
                table: "AuditLogs",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("THROW 51000, 'RefactorAuditLogs cannot be reverted without losing data or restoring anonymized identifiers. Restore the database from a pre-migration backup instead.', 1;");

            migrationBuilder.DropForeignKey(
                name: "FK_AdminAuditLogs_Users_AdminId",
                table: "AdminAuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_Users_UserId",
                table: "AuditLogs");

            migrationBuilder.DropTable(
                name: "RegistrationsLogs");

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_RequestId",
                table: "AdminAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_TargetType_TargetId",
                table: "AdminAuditLogs");

            migrationBuilder.DropColumn(
                name: "ErrorCode",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "ProcessId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "UserAgent",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "ErrorCode",
                table: "AdminAuditLogs");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "AdminAuditLogs");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "AdminAuditLogs");

            migrationBuilder.DropColumn(
                name: "TargetId",
                table: "AdminAuditLogs");

            migrationBuilder.DropColumn(
                name: "TargetType",
                table: "AdminAuditLogs");

            migrationBuilder.RenameColumn(
                name: "UserId",
                table: "AuditLogs",
                newName: "AdminId");

            migrationBuilder.RenameIndex(
                name: "IX_AuditLog_UserId_CreatedAtUtc",
                table: "AuditLogs",
                newName: "IX_AuditLog_AdminId_CreatedAtUtc");

            migrationBuilder.RenameIndex(
                name: "IX_AuditLog_UserId",
                table: "AuditLogs",
                newName: "IX_AuditLog_AdminId");

            migrationBuilder.AlterColumn<string>(
                name: "IpAddress",
                table: "AuditLogs",
                type: "nvarchar(45)",
                maxLength: 45,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(45)",
                oldMaxLength: 45,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Details",
                table: "AdminAuditLogs",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "Action",
                table: "AdminAuditLogs",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.CreateTable(
                name: "AdminRegistrationLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    AdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Details = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    InvitationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IpAddress = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    UserAgent = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminRegistrationLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminRegistrationLogs_AdminId",
                table: "AdminRegistrationLogs",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRegistrationLogs_CreatedAt",
                table: "AdminRegistrationLogs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRegistrationLogs_Email",
                table: "AdminRegistrationLogs",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRegistrationLogs_InvitationId",
                table: "AdminRegistrationLogs",
                column: "InvitationId");

            migrationBuilder.AddForeignKey(
                name: "FK_AdminAuditLogs_Users_AdminId",
                table: "AdminAuditLogs",
                column: "AdminId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLogs_Users_AdminId",
                table: "AuditLogs",
                column: "AdminId",
                principalTable: "Users",
                principalColumn: "Id");
        }
    }
}
