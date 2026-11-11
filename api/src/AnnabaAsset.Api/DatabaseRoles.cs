using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Infrastructure.Persistence;

namespace AnnabaAsset.Api;

/// <summary>
/// Least privilege for the running API. The release step (<c>--migrate</c>) runs as the database owner and, when <c>Database:AppUser</c> is set,
/// makes sure a separate login role exists with only what the application needs at run time: read and write rows, use sequences.
/// It cannot create, alter or drop anything, cannot switch off the append-only triggers on the audit and finance tables, and is not a superuser.
/// Point the API's own connection string at that role.
/// </summary>
public static partial class DatabaseRoles
{
    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")] private static partial Regex RoleName();

    public static async Task EnsureAppRoleAsync(AnnabaAssetDbContext db, string? user, string? password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(user)) return;
        if (!RoleName().IsMatch(user)) throw new InvalidOperationException("Database:AppUser must be a plain lower-case role name (letters, digits, underscore).");
        if (string.IsNullOrEmpty(password) || password.Length < 16) throw new InvalidOperationException("Database:AppPassword must be set (>= 16 characters) when Database:AppUser is.");
        var owner = await db.Database.SqlQuery<string>($"SELECT current_user AS \"Value\"").SingleAsync(ct);
        if (owner == user) throw new InvalidOperationException("Database:AppUser must differ from the owner role that runs the migrations.");

        var pw = "'" + password.Replace("'", "''") + "'"; // DDL takes no bind parameters; the name is validated above and the password is quoted as a literal
        var exists = await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_roles WHERE rolname = {user}").SingleAsync(ct) > 0;
#pragma warning disable EF1002 // validated identifier + escaped literal, see above
        await db.Database.ExecuteSqlRawAsync(exists
            ? $"ALTER ROLE {user} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD {pw}"
            : $"CREATE ROLE {user} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD {pw}", ct);
        await db.Database.ExecuteSqlRawAsync($"""
            DO $$ BEGIN EXECUTE format('GRANT CONNECT ON DATABASE %I TO {user}', current_database()); END $$;
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            GRANT USAGE ON SCHEMA public TO {user};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {user};
            GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA public TO {user};
            ALTER DEFAULT PRIVILEGES FOR ROLE {Quote(owner)} IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {user};
            ALTER DEFAULT PRIVILEGES FOR ROLE {Quote(owner)} IN SCHEMA public GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO {user};
            """, ct);
#pragma warning restore EF1002
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
