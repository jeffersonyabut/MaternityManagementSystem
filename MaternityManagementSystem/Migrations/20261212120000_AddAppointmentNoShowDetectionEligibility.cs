using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MaternityManagementSystem.Migrations;

public partial class AddAppointmentNoShowDetectionEligibility : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsNoShowDetectionEligible",
            table: "Appointments",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE "__AppointmentNoShowEligibilityDowngradeGuard" (
                "Value" INTEGER NOT NULL
            );

            CREATE TEMP TRIGGER "__AppointmentNoShowEligibilityDowngradeGuardTrigger"
            BEFORE INSERT ON "__AppointmentNoShowEligibilityDowngradeGuard"
            WHEN EXISTS (
                SELECT 1 FROM "Appointments"
                WHERE "IsNoShowDetectionEligible" = 1
            )
            BEGIN
                SELECT RAISE(
                    ABORT,
                    'Cannot downgrade while appointments remain eligible for automatic No-show detection. Preserve the eligibility data and retain this migration.'
                );
            END;

            INSERT INTO "__AppointmentNoShowEligibilityDowngradeGuard" ("Value") VALUES (1);
            DROP TRIGGER "__AppointmentNoShowEligibilityDowngradeGuardTrigger";
            DROP TABLE "__AppointmentNoShowEligibilityDowngradeGuard";
            """);

        migrationBuilder.DropColumn(
            name: "IsNoShowDetectionEligible",
            table: "Appointments");
    }
}
