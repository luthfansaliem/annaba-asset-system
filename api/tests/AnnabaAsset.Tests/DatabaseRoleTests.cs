using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using AnnabaAsset.Api;
using AnnabaAsset.Infrastructure.Persistence;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>The running API connects as a least-privilege role prepared by the release step: it can work with rows, but cannot change the schema or the append-only protection.</summary>
[Collection("db")]
public sealed class DatabaseRoleTests(PostgresFixture fx)
{
    [Fact]
    public async Task The_app_role_reads_and_writes_rows_but_cannot_change_the_schema_or_switch_off_the_audit_triggers()
    {
        var (owner, clock, ownerCs) = await fx.NewIsolatedAsync();
        var user = "app_" + Guid.NewGuid().ToString("N")[..10]; var password = "Pw-" + Guid.NewGuid().ToString("N");
        using (var scope = owner.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>();
            await DatabaseRoles.EnsureAppRoleAsync(db, user, password);
            await DatabaseRoles.EnsureAppRoleAsync(db, user, password); // a second release step is harmless
        }
        var appCs = new NpgsqlConnectionStringBuilder(ownerCs) { Username = user, Password = password }.ConnectionString;

        await using (var conn = new NpgsqlConnection(appCs))
        {
            await conn.OpenAsync();
            Assert.False((bool)(await new NpgsqlCommand("SELECT rolsuper FROM pg_roles WHERE rolname = current_user", conn).ExecuteScalarAsync())!);
            Assert.True((long)(await new NpgsqlCommand("SELECT count(*) FROM tenants", conn).ExecuteScalarAsync())! >= 1);
            foreach (var ddl in new[] { "DROP TABLE assets", "ALTER TABLE audit_events DISABLE TRIGGER ALL", "CREATE TABLE sneaky (id int)", "TRUNCATE audit_events" })
            {
                var e = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(ddl, conn).ExecuteNonQueryAsync());
                Assert.True(e.SqlState == "42501", $"{ddl} → {e.SqlState} {e.MessageText}"); // insufficient_privilege
            }
        }

        // the whole API works on that role: readiness (reads the migration history) and a sign-in attempt (writes a rate-limit row and an audit event)
        await using var api = new ApiFactory(appCs, clock);
        var http = api.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready")).StatusCode);
        var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email = "nobody@example.test", password = "wrong-password-123" }) };
        login.Headers.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey); login.Headers.Add("Origin", ApiFactory.Origin); login.Headers.Add("X-Forwarded-For", TestBrowser.NewIp());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(login)).StatusCode);
        await owner.DisposeAsync();
    }

    [Theory]
    [InlineData("Robert'); DROP TABLE x;--")]
    [InlineData("UPPER")]
    public async Task Unsafe_role_names_are_refused(string name)
    {
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseRoles.EnsureAppRoleAsync(db, name, "long-enough-password-123"));
    }
}
