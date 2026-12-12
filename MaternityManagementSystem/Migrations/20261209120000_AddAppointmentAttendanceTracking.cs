using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaternityManagementSystem.Migrations;

public partial class AddAppointmentAttendanceTracking : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AttendanceStatus",
            table: "Appointments",
            type: "TEXT",
            maxLength: 30,
            nullable: false,
            defaultValue: "NotRecorded");

        migrationBuilder.AddColumn<DateTime>(
            name: "ArrivedAtUtc",
            table: "Appointments",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ArrivedByStaffId",
            table: "Appointments",
            type: "INTEGER",
            nullable: true);

    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE "__AppointmentAttendanceDowngradeGuard" (
                "Value" INTEGER NOT NULL
            );

            CREATE TEMP TRIGGER "__AppointmentAttendanceDowngradeGuardTrigger"
            BEFORE INSERT ON "__AppointmentAttendanceDowngradeGuard"
            WHEN EXISTS (
                SELECT 1 FROM "Appointments"
                WHERE "AttendanceStatus" <> 'NotRecorded'
                    OR "ArrivedAtUtc" IS NOT NULL
                    OR "ArrivedByStaffId" IS NOT NULL
            )
            BEGIN
                SELECT RAISE(
                    ABORT,
                    'Cannot downgrade while appointment attendance data exists. Preserve the records and retain this migration.'
                );
            END;

            INSERT INTO "__AppointmentAttendanceDowngradeGuard" ("Value") VALUES (1);
            DROP TRIGGER "__AppointmentAttendanceDowngradeGuardTrigger";
            DROP TABLE "__AppointmentAttendanceDowngradeGuard";
            """);

        migrationBuilder.DropColumn(name: "AttendanceStatus", table: "Appointments");
        migrationBuilder.DropColumn(name: "ArrivedAtUtc", table: "Appointments");
        migrationBuilder.DropColumn(name: "ArrivedByStaffId", table: "Appointments");
    }
}
