using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Infrastructure.Persistence;

namespace AnnabaAsset.Api;

/// <summary>
/// Demo accounts for presentations: one person per role (asset manager, custodian, technician, finance, auditor, user admin) plus employees, so every
/// screen and every hand-over between roles can be shown live. Run once, as a release-style step, never from HTTP:
/// <code>DEMO_USERS_PASSWORD='…' [DEMO_TENANT=slug] [DEMO_EMAIL_DOMAIN=demo.annabadigital.io] dotnet AnnabaAsset.Api.dll --seed-demo-users</code>
/// The password comes from the environment of whoever runs the command (never from configuration files). Existing accounts are left untouched.
/// Afterwards <c>scripts/seed-demo.mjs</c> signs in as these people to create requests, confirmations and approvals.
/// Use a separate demo organisation (or a database without real people): the accounts get a known password.
/// </summary>
public static class DemoUsers
{
    public sealed record Person(string Local, string Name, string Role, string Department, string JobTitle);

    /// <summary>Kept in step with <c>scripts/seed-demo.mjs</c>, which finds these people by e-mail.</summary>
    public static readonly Person[] People =
    [
        new("andi.saputra", "Andi Saputra", "asset_manager", "General Affairs", "Manajer Aset"),
        new("siti.rahmawati", "Siti Rahmawati", "asset_custodian", "General Affairs", "Staf Kustodian Aset"),
        new("bambang.hidayat", "Bambang Hidayat", "technician", "Produksi", "Teknisi Pemeliharaan"),
        new("dewi.anggraini", "Dewi Anggraini", "finance_controller", "Keuangan", "Kontroler Keuangan"),
        new("hendra.kurniawan", "Hendra Kurniawan", "user_admin", "Human Capital", "Admin SDM"),
        new("ratna.wulandari", "Ratna Wulandari", "security_auditor", "Audit Internal", "Auditor Internal"),
        new("agus.setiawan", "Agus Setiawan", "user", "Operasional", "Supervisor Operasional"),
        new("putri.maharani", "Putri Maharani", "user", "Teknologi Informasi", "Staf IT Support"),
        new("fajar.ramadhan", "Fajar Ramadhan", "user", "Produksi", "Operator Produksi"),
        new("nina.oktaviani", "Nina Oktaviani", "user", "Logistik", "Koordinator Gudang"),
        new("rudi.hermawan", "Rudi Hermawan", "user", "Penjualan", "Account Executive"),
        new("intan.permatasari", "Intan Permatasari", "user", "Keuangan", "Staf Akuntansi"),
        new("yoga.prasetyo", "Yoga Prasetyo", "user", "Pemasaran", "Desainer Grafis"),
        new("lukman.hakim", "Lukman Hakim", "user", "Penjualan", "Sales Lapangan"),
        new("dimas.saputro", "Dimas Saputro", "user", "Operasional", "Staf Operasional"),
    ];

    public static async Task<int> RunAsync(IServiceProvider sp)
    {
        var password = Environment.GetEnvironmentVariable("DEMO_USERS_PASSWORD");
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12) { Console.Error.WriteLine("Set DEMO_USERS_PASSWORD (at least 12 characters) for the demo accounts."); return 2; }
        var slug = (Environment.GetEnvironmentVariable("DEMO_TENANT") ?? "").Trim().ToLowerInvariant();
        var domain = (Environment.GetEnvironmentVariable("DEMO_EMAIL_DOMAIN") ?? "demo.annabadigital.io").Trim().TrimStart('@').ToLowerInvariant();

        var db = sp.GetRequiredService<AnnabaAssetDbContext>();
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var now = sp.GetRequiredService<IClock>().UtcNow;

        var tenant = slug.Length == 0
            ? await db.Tenants.SingleAsync(t => t.Id == Tenant.DefaultId)
            : await db.Tenants.SingleOrDefaultAsync(t => t.Slug == slug);
        if (tenant is null) { Console.Error.WriteLine($"No organisation with the slug '{slug}'. Create it first (Administration → Organisations)."); return 2; }

        var roles = await db.Roles.IgnoreQueryFilters().Where(r => r.TenantId == tenant.Id && r.ArchivedAt == null).ToDictionaryAsync(r => r.Key);
        var hash = hasher.Hash(password);
        int made = 0, kept = 0;
        Console.WriteLine($"Demo accounts in '{tenant.Name}' ({tenant.Slug}):");
        foreach (var p in People)
        {
            var email = $"{p.Local}@{domain}";
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email)) { kept++; Console.WriteLine($"  = {email,-42} {p.Role} (already there, left as it is)"); continue; }
            if (!roles.TryGetValue(p.Role, out var role)) { Console.Error.WriteLine($"  ! role '{p.Role}' is missing or archived in this organisation; {email} skipped"); continue; }
            var u = new User { TenantId = tenant.Id, Email = email, Name = p.Name, Status = UserStatus.Active, EmailVerifiedAt = now, CreatedAt = now, UpdatedAt = now };
            u.Credential = new UserCredential { PasswordHash = hash, PasswordChangedAt = now };
            // demo addresses do not receive mail: keep notification e-mail off so the outbox is not filled with undeliverable messages
            u.Profile = new UserProfile { Department = p.Department, JobTitle = p.JobTitle, NotifyEmail = false, NotifySecurity = false, NotifyProduct = false };
            u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now });
            db.Users.Add(u);
            made++;
            Console.WriteLine($"  + {email,-42} {p.Role}");
        }
        await db.SaveChangesAsync();
        Console.WriteLine($"{made} created, {kept} already present. Next: node scripts/seed-demo.mjs (with DEMO_USERS_PASSWORD and DEMO_EMAIL_DOMAIN set the same way).");
        return 0;
    }
}
