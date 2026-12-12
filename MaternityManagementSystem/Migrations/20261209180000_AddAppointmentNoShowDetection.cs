using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaternityManagementSystem.Migrations;

public partial class AddAppointmentNoShowDetection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "NoShowDetectedAtUtc",
            table: "Appointments",
            type: "TEXT",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE "__AppointmentNoShowDowngradeGuard" (
                "Value" INTEGER NOT NULL
            );

            CREATE TEMP TRIGGER "__AppointmentNoShowDowngradeGuardTrigger"
            BEFORE INSERT ON "__AppointmentNoShowDowngradeGuard"
            WHEN EXISTS (
                SELECT 1 FROM "Appointments"
                WHERE "NoShowDetectedAtUtc" IS NOT NULL
            )
            BEGIN
                SELECT RAISE(
                    ABORT,
                    'Cannot downgrade while automatic No-show detection timestamps exist. Preserve the records and retain this migration.'
                );
            END;

            INSERT INTO "__AppointmentNoShowDowngradeGuard" ("Value") VALUES (1);
            DROP TRIGGER "__AppointmentNoShowDowngradeGuardTrigger";
            DROP TABLE "__AppointmentNoShowDowngradeGuard";
            """);

        migrationBuilder.DropColumn(
            name: "NoShowDetectedAtUtc",
            table: "Appointments");
    }
}
