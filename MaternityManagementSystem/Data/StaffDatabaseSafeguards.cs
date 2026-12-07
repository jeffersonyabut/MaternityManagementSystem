using Microsoft.EntityFrameworkCore;

namespace MaternityManagementSystem.Data;

/// <summary>
/// Reinstalls SQLite triggers that protect staff roles and setup state. SQLite
/// table-rebuild migrations can drop triggers attached to the rebuilt table,
/// so startup re-applies this idempotent DDL after all EF migrations.
/// </summary>
public static class StaffDatabaseSafeguards
{
    public const string TriggerDdl = """
        CREATE TRIGGER IF NOT EXISTS "TR_StaffMembers_ValidateRole_Insert"
        BEFORE INSERT ON "StaffMembers"
        WHEN NEW."Role" NOT IN ('SuperAdmin', 'Admin', 'Staff')
        BEGIN
            SELECT RAISE(ABORT, 'Invalid staff role. Allowed roles: SuperAdmin, Admin, Staff.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_StaffMembers_ValidateRole_Update"
        BEFORE UPDATE OF "Role" ON "StaffMembers"
        WHEN NEW."Role" NOT IN ('SuperAdmin', 'Admin', 'Staff')
        BEGIN
            SELECT RAISE(ABORT, 'Invalid staff role. Allowed roles: SuperAdmin, Admin, Staff.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_StaffMembers_ProtectSuperAdmin_Delete"
        BEFORE DELETE ON "StaffMembers"
        WHEN OLD."Role" = 'SuperAdmin'
          AND EXISTS (
              SELECT 1 FROM "ApplicationSetupStates"
              WHERE "Id" = 1
                AND "State" IN ('FreshSetupCompleted', 'LegacyEnrollmentCompleted'))
        BEGIN
            SELECT RAISE(ABORT, 'The enrolled Super Admin account cannot be deleted.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_StaffMembers_ProtectSuperAdmin_Demotion"
        BEFORE UPDATE OF "Role" ON "StaffMembers"
        WHEN OLD."Role" = 'SuperAdmin'
          AND NEW."Role" <> 'SuperAdmin'
          AND EXISTS (
              SELECT 1 FROM "ApplicationSetupStates"
              WHERE "Id" = 1
                AND "State" IN ('FreshSetupCompleted', 'LegacyEnrollmentCompleted'))
        BEGIN
            SELECT RAISE(ABORT, 'The enrolled Super Admin role cannot be removed.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_StaffMembers_ProtectSuperAdmin_Deactivation"
        BEFORE UPDATE OF "IsActive" ON "StaffMembers"
        WHEN OLD."Role" = 'SuperAdmin'
          AND NEW."IsActive" = 0
          AND EXISTS (
              SELECT 1 FROM "ApplicationSetupStates"
              WHERE "Id" = 1
                AND "State" IN ('FreshSetupCompleted', 'LegacyEnrollmentCompleted'))
        BEGIN
            SELECT RAISE(ABORT, 'The enrolled Super Admin account cannot be deactivated.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_ApplicationSetupStates_RequireSuperAdmin"
        BEFORE UPDATE OF "State" ON "ApplicationSetupStates"
        WHEN NEW."State" IN ('FreshSetupCompleted', 'LegacyEnrollmentCompleted')
          AND (SELECT COUNT(*) FROM "StaffMembers" WHERE "Role" = 'SuperAdmin') <> 1
        BEGIN
            SELECT RAISE(ABORT, 'Setup cannot be completed without exactly one Super Admin account.');
        END;

        CREATE TRIGGER IF NOT EXISTS "TR_ApplicationSetupStates_ProtectCompletion"
        BEFORE UPDATE OF "State" ON "ApplicationSetupStates"
        WHEN OLD."State" IN ('FreshSetupCompleted', 'LegacyEnrollmentCompleted')
          AND NEW."State" <> OLD."State"
        BEGIN
            SELECT RAISE(ABORT, 'Completed setup state cannot be changed.');
        END;
        """;

    public static Task EnsureAsync(ClinicDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.ExecuteSqlRawAsync(TriggerDdl);
    }
}
