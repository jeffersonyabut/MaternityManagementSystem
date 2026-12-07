using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

internal static class TestStaffSeeder
{
    public static async Task AddAsync(
        IDbContextFactory<ClinicDbContext> factory,
        Staff staff)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(staff);
        staff.Username = staff.Username.Trim();
        staff.NormalizedUsername = UsernameNormalizer.Normalize(staff.Username);

        await using var db = await factory.CreateDbContextAsync();
        db.StaffMembers.Add(staff);
        await db.SaveChangesAsync();
    }
}
