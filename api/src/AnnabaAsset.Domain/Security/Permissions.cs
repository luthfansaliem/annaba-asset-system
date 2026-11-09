namespace AnnabaAsset.Domain.Security;

/// <summary>Permission catalog — single source of truth (seeded into the DB, never edited at runtime).</summary>
public static class Permissions
{
    public const string UsersRead = "users.read";
    public const string UsersCreate = "users.create";
    public const string UsersUpdate = "users.update";
    public const string UsersSuspend = "users.suspend";
    public const string UsersAssignRole = "users.assign_role";
    public const string InvitationsRead = "invitations.read";
    public const string InvitationsManage = "invitations.manage";
    public const string RolesRead = "roles.read";
    public const string RolesCreate = "roles.create";
    public const string RolesUpdate = "roles.update";
    public const string PermissionsRead = "permissions.read";
    public const string PermissionsAssign = "permissions.assign";
    public const string SessionsReadAll = "sessions.read_all";
    public const string SessionsRevoke = "sessions.revoke";
    public const string AuditRead = "audit.read";
    public const string SecurityRead = "security.read";
    public const string SettingsManage = "settings.manage";
    public const string TenantsManage = "tenants.manage";
    public const string UsersResetCredentials = "users.reset_credentials";
    public const string AssetsRead = "assets.read";
    public const string AssetsCreate = "assets.create";
    public const string AssetsUpdate = "assets.update";
    public const string AssetsDelete = "assets.delete";
    public const string AssetsViewCost = "assets.view_cost";
    public const string ReportsRead = "asset_reports.read";
    public const string ReportsExport = "asset_reports.export";
    public const string IntegrationsManage = "integrations.manage";
    public const string FinanceRead = "finance.read";
    public const string FinanceManage = "finance.manage";
    public const string DisposalRequest = "disposal.request";
    public const string DisposalApprove = "disposal.approve";
    public const string MaintenanceRead = "maintenance.read";
    public const string MaintenanceExecute = "maintenance.execute";
    public const string MaintenanceManage = "maintenance.manage";
    public const string StocktakeRead = "stocktake.read";
    public const string StocktakeCount = "stocktake.count";
    public const string StocktakeManage = "stocktake.manage";
    public const string AssetRequestsApprove = "asset_requests.approve";
    public const string AssetsAssign = "assets.assign";
    public const string AssetsImport = "assets.import";
    public const string AssetsExport = "assets.export";
    public const string AssetMasterRead = "asset_master.read";
    public const string AssetMasterManage = "asset_master.manage";

    public sealed record Def(string Key, string Module, string Description, bool Critical = false);

    public static readonly IReadOnlyList<Def> Catalog =
    [
        new(UsersRead, "Users", "View users and their details"),
        new(UsersCreate, "Users", "Create users"),
        new(UsersUpdate, "Users", "Edit user profiles"),
        new(UsersSuspend, "Users", "Suspend, deactivate and unlock accounts"),
        new(UsersAssignRole, "Users", "Assign and remove roles on users", true),
        new(UsersResetCredentials, "Users", "Reset someone's two-step verification and require a new password", true),
        new(InvitationsRead, "Invitations", "View invitations"),
        new(InvitationsManage, "Invitations", "Create, resend and revoke invitations"),
        new(RolesRead, "Roles", "View roles"),
        new(RolesCreate, "Roles", "Create and duplicate roles"),
        new(RolesUpdate, "Roles", "Edit and archive roles"),
        new(PermissionsRead, "Permissions", "View permission catalog and access matrix"),
        new(PermissionsAssign, "Permissions", "Change role permission assignments", true),
        new(SessionsReadAll, "Sessions", "View sessions of other users"),
        new(SessionsRevoke, "Sessions", "Revoke sessions of other users"),
        new(AuditRead, "Monitoring", "View audit logs"),
        new(SecurityRead, "Monitoring", "View and acknowledge security events"),
        new(SettingsManage, "Administration", "Manage system settings", true),
        new(TenantsManage, "Administration", "Create and suspend tenants (platform organisation only)", true),
        new(AssetsRead, "Assets", "View the asset register"),
        new(AssetsCreate, "Assets", "Register new assets"),
        new(AssetsUpdate, "Assets", "Edit assets"),
        new(AssetsDelete, "Assets", "Archive and restore assets"),
        new(AssetsViewCost, "Assets", "See what assets cost", true),
        new(AssetsAssign, "Assets", "Hand assets out to people and take them back"),
        new(AssetRequestsApprove, "Assets", "Decide asset requests and damage or loss reports"),
        new(ReportsRead, "Reports", "View the standard asset reports"),
        new(ReportsExport, "Reports", "Download asset reports as CSV"),
        new(IntegrationsManage, "Administration", "Manage API keys and webhooks", true),
        new(FinanceRead, "Finance", "View book values, depreciation and disposals"),
        new(FinanceManage, "Finance", "Set depreciation policy, run depreciation and close periods", true),
        new(DisposalRequest, "Finance", "Ask for an asset to be taken out of the books"),
        new(DisposalApprove, "Finance", "Approve or reject disposals", true),
        new(MaintenanceRead, "Maintenance", "View work orders and maintenance schedules"),
        new(MaintenanceExecute, "Maintenance", "Work on assigned work orders and record costs"),
        new(MaintenanceManage, "Maintenance", "Create, assign and close work orders; manage schedules"),
        new(StocktakeRead, "Stocktake", "View physical counts and their results"),
        new(StocktakeCount, "Stocktake", "Scan and count assets during a physical count"),
        new(StocktakeManage, "Stocktake", "Start, reconcile and close physical counts", true),
        new(AssetsImport, "Assets", "Import assets from a CSV file"),
        new(AssetsExport, "Assets", "Export the asset register to CSV"),
        new(AssetMasterRead, "Assets", "View asset categories, locations and cost centers"),
        new(AssetMasterManage, "Assets", "Manage asset categories, locations and cost centers"),
    ];

    public static IEnumerable<string> All => Catalog.Select(c => c.Key);
}

/// <summary>Seed roles (matches docs/09-rbac-matrix.md).</summary>
public static class SystemRoles
{
    public const string SuperAdmin = "super_admin";
    public const string UserAdmin = "user_admin";
    public const string SecurityAuditor = "security_auditor";
    public const string User = "user";
    public const string AssetManager = "asset_manager";
    public const string AssetCustodian = "asset_custodian";
    public const string Technician = "technician";
    public const string FinanceController = "finance_controller";

    public sealed record Def(string Key, string Name, string Description, bool Protected, string[] Permissions);

    public static readonly IReadOnlyList<Def> Seed =
    [
        new(SuperAdmin, "Super Admin", "Unrestricted access. Permission set is immutable.", true, [.. Permissions.All]),
        new(UserAdmin, "User Admin", "Manages users and invitations.", false,
        [
            Permissions.UsersRead, Permissions.UsersCreate, Permissions.UsersUpdate, Permissions.UsersSuspend, Permissions.UsersAssignRole,
            Permissions.InvitationsRead, Permissions.InvitationsManage, Permissions.RolesRead, Permissions.SessionsReadAll, Permissions.SessionsRevoke,
        ]),
        new(SecurityAuditor, "Security Auditor", "Read-only access to monitoring and sessions.", false,
        [
            Permissions.UsersRead, Permissions.RolesRead, Permissions.PermissionsRead, Permissions.SessionsReadAll, Permissions.AuditRead, Permissions.SecurityRead,
            Permissions.AssetsRead, Permissions.AssetsViewCost, Permissions.AssetMasterRead, Permissions.StocktakeRead, Permissions.FinanceRead, Permissions.ReportsRead, Permissions.ReportsExport,
        ]),
        new(User, "User", "Self-service only. No administrative permissions.", false, []),
        new(AssetManager, "Asset Manager", "Oversees the asset register, master data and costs.", false,
        [
            Permissions.AssetsRead, Permissions.AssetsCreate, Permissions.AssetsUpdate, Permissions.AssetsDelete, Permissions.AssetsViewCost,
            Permissions.AssetsAssign, Permissions.AssetRequestsApprove, Permissions.AssetsImport, Permissions.AssetsExport, Permissions.AssetMasterRead, Permissions.AssetMasterManage,
            Permissions.StocktakeRead, Permissions.StocktakeCount, Permissions.StocktakeManage,
            Permissions.MaintenanceRead, Permissions.MaintenanceExecute, Permissions.MaintenanceManage,
            Permissions.FinanceRead, Permissions.DisposalRequest, Permissions.ReportsRead, Permissions.ReportsExport,
        ]),
        new(AssetCustodian, "Asset Custodian", "Registers and updates assets. Cannot archive them or see costs.", false,
        [
            Permissions.AssetsRead, Permissions.AssetsCreate, Permissions.AssetsUpdate, Permissions.AssetsAssign, Permissions.AssetRequestsApprove, Permissions.AssetsImport, Permissions.AssetMasterRead,
            Permissions.StocktakeRead, Permissions.StocktakeCount, Permissions.MaintenanceRead, Permissions.ReportsRead,
        ]),
        new(FinanceController, "Finance Controller", "Sets depreciation, runs and closes periods, approves disposals.", false,
        [
            Permissions.AssetsRead, Permissions.AssetsViewCost, Permissions.FinanceRead, Permissions.FinanceManage, Permissions.DisposalApprove, Permissions.AssetsExport, Permissions.ReportsRead, Permissions.ReportsExport,
        ]),
        new(Technician, "Technician", "Works on assigned maintenance and records costs.", false,
        [
            Permissions.AssetsRead, Permissions.MaintenanceRead, Permissions.MaintenanceExecute,
        ]),
    ];
}
