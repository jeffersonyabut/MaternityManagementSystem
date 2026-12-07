
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Services;

public sealed class AuthorizationService
{
    private readonly SessionService _sessionService;
    private readonly StaffRepository _staffRepository;

    public AuthorizationService(SessionService sessionService)
        : this(sessionService, new StaffRepository())
    {
    }

    public AuthorizationService(
        SessionService sessionService,
        StaffRepository staffRepository)
    {
        ArgumentNullException.ThrowIfNull(sessionService);
        ArgumentNullException.ThrowIfNull(staffRepository);

        _sessionService = sessionService;
        _staffRepository = staffRepository;
    }

    public bool IsAuthenticated =>
        _sessionService.IsAuthenticated;

    public UserSession? CurrentUser => _sessionService.CurrentUser;

    public bool IsAdmin =>
        _sessionService.CurrentUser?.IsAdmin == true;

    public bool IsSuperAdmin =>
        _sessionService.CurrentUser?.IsSuperAdmin == true;

    public bool IsAdministrator =>
        _sessionService.CurrentUser?.IsAdministrator == true;

    public bool IsStaff =>
        _sessionService.CurrentUser?.IsStaff == true;

    public bool CanManageStaff => IsAdministrator;

    public bool CanManageStaffAccounts => IsAdministrator;

    public bool CanManageAdminAccounts => IsSuperAdmin;

    public bool CanManageTargetRole(string? role)
    {
        if (!IsAdministrator || string.Equals(
                role,
                StaffRoles.SuperAdmin,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsSuperAdmin || string.Equals(
            role,
            StaffRoles.Staff,
            StringComparison.OrdinalIgnoreCase);
    }

    public bool CanManageSystemSettings => IsAdministrator;

    public bool CanViewAuditLogs => IsAdministrator;

    public async Task EnsureAuthenticatedAsync()
    {
        var currentUser = _sessionService.CurrentUser;

        if (currentUser is null)
        {
            throw new UnauthorizedAccessException(
                "You must be logged in to perform this action.");
        }

        var staff = await _staffRepository.GetByIdAsync(
            currentUser.StaffId);

        bool sessionIsValid =
            staff is not null &&
            StaffRoles.IsValid(staff.Role) &&
            staff.IsActive &&
            string.Equals(
                staff.Role,
                currentUser.Role,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                staff.SecurityStamp,
                currentUser.SecurityStamp,
                StringComparison.Ordinal);

        if (!sessionIsValid)
        {
            _sessionService.ExpireSession();

            throw new UnauthorizedAccessException(
                "Your account is no longer authorized. Please sign in again.");
        }
    }

    public async Task EnsureAdminAsync()
    {
        await EnsureAuthenticatedAsync();

        if (!IsAdministrator)
        {
            throw new UnauthorizedAccessException(
                "You do not have permission to perform this action.");
        }
    }

    public async Task EnsureSuperAdminAsync()
    {
        await EnsureAuthenticatedAsync();

        if (!IsSuperAdmin)
        {
            throw new UnauthorizedAccessException(
                "Only the Super Admin can perform this action.");
        }
    }

    public async Task EnsureCanManageStaffAccountsAsync()
    {
        await EnsureAuthenticatedAsync();

        if (!CanManageStaffAccounts)
        {
            throw new UnauthorizedAccessException(
                "You do not have permission to manage accounts.");
        }
    }

    public async Task EnsureCanManageAdminAccountsAsync()
    {
        await EnsureAuthenticatedAsync();

        if (!CanManageAdminAccounts)
        {
            throw new UnauthorizedAccessException(
                "Only the Super Admin can manage Admin accounts.");
        }
    }
}
