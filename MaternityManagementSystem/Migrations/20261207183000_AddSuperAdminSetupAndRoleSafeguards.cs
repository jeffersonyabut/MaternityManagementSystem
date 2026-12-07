using Microsoft.EntityFrameworkCore.Migrations;
using MaternityManagementSystem.Data;

#nullable disable

namespace MaternityManagementSystem.Migrations;

/// <inheritdoc />
public partial class AddSuperAdminSetupAndRoleSafeguards : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Validate before adding any constraint. The temporary CHECK table
        // makes an invalid persisted role fail this migration transaction.
        migrationBuilder.Sql(
            "CREATE TEMP TABLE \"_GoldiRoleValidation\" (" +
            "\"Role\" TEXT NOT NULL CHECK (\"Role\" IN " +
            "('SuperAdmin', 'Admin', 'Staff'))); " +
            "INSERT INTO \"_GoldiRoleValidation\" (\"Role\") " +
            "SELECT \"Role\" FROM \"StaffMembers\"; " +
            "DROP TABLE \"_GoldiRoleValidation\";");

        migrationBuilder.CreateTable(
            name: "ApplicationSetupStates",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApplicationSetupStates", x => x.Id);
                table.CheckConstraint(
                    "CK_ApplicationSetupStates_SingletonAndState",
                    "\"Id\" = 1 AND \"State\" IN " +
                    "('FreshSetupPending', 'FreshSetupCompleted', " +
                    "'LegacyEnrollmentPending', 'LegacyEnrollmentCompleted')");
            });

        migrationBuilder.CreateIndex(
            name: "IX_StaffMembers_SingleSuperAdmin",
            table: "StaffMembers",
            column: "Role",
            unique: true,
            filter: "\"Role\" = 'SuperAdmin'");

        migrationBuilder.Sql(StaffDatabaseSafeguards.TriggerDdl);

        migrationBuilder.Sql(
            "INSERT INTO \"ApplicationSetupStates\" (\"Id\", \"State\", \"UpdatedAtUtc\") " +
            "SELECT 1, CASE " +
            "WHEN EXISTS (SELECT 1 FROM \"StaffMembers\" WHERE \"Role\" = 'SuperAdmin') THEN 'LegacyEnrollmentCompleted' " +
            "WHEN EXISTS (SELECT 1 FROM \"StaffMembers\") " +
            "OR EXISTS (SELECT 1 FROM \"Patients\") " +
            "OR EXISTS (SELECT 1 FROM \"Pregnancies\") " +
            "OR EXISTS (SELECT 1 FROM \"PrenatalVisits\") " +
            "OR EXISTS (SELECT 1 FROM \"VitalSigns\") " +
            "OR EXISTS (SELECT 1 FROM \"RecordVersions\") " +
            "OR EXISTS (SELECT 1 FROM \"LaboratoryResults\") " +
            "OR EXISTS (SELECT 1 FROM \"Appointments\") " +
            "OR EXISTS (SELECT 1 FROM \"AppointmentSmsReminders\") " +
            "OR EXISTS (SELECT 1 FROM \"AuditLogs\") " +
            "OR EXISTS (SELECT 1 FROM \"SystemSettings\" WHERE \"Key\" NOT LIKE 'Internal.%') " +
            "THEN 'LegacyEnrollmentPending' ELSE 'FreshSetupPending' END, CURRENT_TIMESTAMP;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "DROP TRIGGER IF EXISTS \"TR_ApplicationSetupStates_ProtectCompletion\"; " +
            "DROP TRIGGER IF EXISTS \"TR_ApplicationSetupStates_RequireSuperAdmin\"; " +
            "DROP TRIGGER IF EXISTS \"TR_StaffMembers_ProtectSuperAdmin_Deactivation\"; " +
            "DROP TRIGGER IF EXISTS \"TR_StaffMembers_ProtectSuperAdmin_Demotion\"; " +
            "DROP TRIGGER IF EXISTS \"TR_StaffMembers_ProtectSuperAdmin_Delete\"; " +
            "DROP TRIGGER IF EXISTS \"TR_StaffMembers_ValidateRole_Update\"; " +
            "DROP TRIGGER IF EXISTS \"TR_StaffMembers_ValidateRole_Insert\";");

        migrationBuilder.DropIndex(
            name: "IX_StaffMembers_SingleSuperAdmin",
            table: "StaffMembers");

        migrationBuilder.DropTable(
            name: "ApplicationSetupStates");
    }
}
