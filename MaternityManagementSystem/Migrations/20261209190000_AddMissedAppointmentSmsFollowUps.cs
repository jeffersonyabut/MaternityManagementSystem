using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaternityManagementSystem.Migrations;

public partial class AddMissedAppointmentSmsFollowUps : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "NoShowDetectedAtUtcSnapshot",
            table: "AppointmentSmsReminders",
            type: "TEXT",
            nullable: true);

        migrationBuilder.DropIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_ScheduleRevision_ConsentGeneration_ReminderType",
            table: "AppointmentSmsReminders");

        migrationBuilder.CreateIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_ScheduleRevision_ConsentGeneration_ReminderType",
            table: "AppointmentSmsReminders",
            columns: new[] { "AppointmentId", "ScheduleRevision", "ConsentGeneration", "ReminderType" },
            unique: true,
            filter: "\"ReminderType\" IN ('Advance3Day', 'Final24Hour')");

        migrationBuilder.CreateIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_NoShowDetectedAtUtcSnapshot_ReminderType",
            table: "AppointmentSmsReminders",
            columns: new[] { "AppointmentId", "NoShowDetectedAtUtcSnapshot", "ReminderType" },
            unique: true,
            filter: "\"ReminderType\" IN ('MissedFollowUp1', 'MissedFollowUp2', 'MissedFollowUp3')");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Older builds cannot interpret these reminder type values. Refuse a
        // downgrade that would make retained follow-up history unreadable.
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE "__MissedFollowUpDowngradeGuard" (
                "Value" INTEGER NOT NULL
            );

            CREATE TEMP TRIGGER "__MissedFollowUpDowngradeGuardTrigger"
            BEFORE INSERT ON "__MissedFollowUpDowngradeGuard"
            WHEN EXISTS (
                SELECT 1 FROM "AppointmentSmsReminders"
                WHERE "ReminderType" IN ('MissedFollowUp1', 'MissedFollowUp2', 'MissedFollowUp3')
            )
            BEGIN
                SELECT RAISE(
                    ABORT,
                    'Cannot downgrade while missed appointment follow-up history exists. Preserve the rows and retain this migration.'
                );
            END;

            INSERT INTO "__MissedFollowUpDowngradeGuard" ("Value") VALUES (1);
            DROP TRIGGER "__MissedFollowUpDowngradeGuardTrigger";
            DROP TABLE "__MissedFollowUpDowngradeGuard";
            """);

        migrationBuilder.DropIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_NoShowDetectedAtUtcSnapshot_ReminderType",
            table: "AppointmentSmsReminders");

        migrationBuilder.DropIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_ScheduleRevision_ConsentGeneration_ReminderType",
            table: "AppointmentSmsReminders");

        migrationBuilder.DropColumn(
            name: "NoShowDetectedAtUtcSnapshot",
            table: "AppointmentSmsReminders");

        migrationBuilder.CreateIndex(
            name: "IX_AppointmentSmsReminders_AppointmentId_ScheduleRevision_ConsentGeneration_ReminderType",
            table: "AppointmentSmsReminders",
            columns: new[] { "AppointmentId", "ScheduleRevision", "ConsentGeneration", "ReminderType" },
            unique: true);
    }
}
