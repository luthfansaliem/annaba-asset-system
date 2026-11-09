using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;
using Xunit.Abstractions;

namespace AnnabaAsset.Tests;

/// <summary>
/// Many people using the system at once, spread over two API instances: reads and writes mixed. Nothing may fail with a server error, nothing may be lost,
/// and the slowest request stays within a sensible limit. (Numbers are printed; the limits are generous because test machines vary.)
/// </summary>
[Collection("db")]
public sealed class ConcurrentUsersTests(PostgresFixture fx, ITestOutputHelper output) : IAsyncLifetime
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private ApiFactory _b = null!;
    public Task InitializeAsync() { _b = new ApiFactory(fx.AdminConnectionString, fx.Clock); _ = _b.Services; return Task.CompletedTask; }
    public async Task DisposeAsync() => await _b.DisposeAsync();

    [Fact]
    public async Task Sixty_people_working_at_once_over_two_instances_get_no_server_errors_and_lose_nothing()
    {
        const int People = 60; const int Rounds = 12;
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "cu" + tenant.ToString("N")[..8], Name = "Busy org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });

        var emails = new List<string>();
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var role = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == "asset_manager");
            var hash = hasher.Hash(Seed.Password);
            for (var i = 0; i < People; i++)
            {
                var email = $"busy{i}-{Guid.NewGuid():N}@test.local"; emails.Add(email);
                var u = new User { TenantId = tenant, Email = email, Name = "Busy " + i, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
                u.Credential = new UserCredential { PasswordHash = hash, PasswordChangedAt = now }; u.Profile = new UserProfile(); u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now }); db.Users.Add(u);
            }
            return await db.SaveChangesAsync();
        });

        var people = new List<TestBrowser>();
        foreach (var batch in emails.Chunk(10))
            people.AddRange(await Task.WhenAll(batch.Select(async e => { var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(e, Seed.Password)).StatusCode); return b; })));
        var cat = (await (await people[0].Post("/api/asset-categories", new { name = "Busy cat", codePrefix = "B" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant() })).Body()).GetProperty("id").GetGuid();
        var seedAssets = new List<Guid>();
        for (var i = 0; i < 20; i++) seedAssets.Add((await (await people[0].Post("/api/assets", new { name = "Seed " + i, categoryId = cat, status = "InStock" })).Body()).GetProperty("id").GetGuid());

        var times = new System.Collections.Concurrent.ConcurrentBag<long>(); var failures = new System.Collections.Concurrent.ConcurrentBag<string>(); var created = 0;
        async Task Hit(TestBrowser b, string what, Func<Task<HttpResponseMessage>> call, params HttpStatusCode[] expected)
        {
            var sw = Stopwatch.StartNew(); var res = await call(); sw.Stop(); times.Add(sw.ElapsedMilliseconds);
            if (!(expected.Length == 0 ? res.IsSuccessStatusCode : expected.Contains(res.StatusCode))) failures.Add($"{what}: {(int)res.StatusCode}");
        }
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(people.Select((p, idx) => Task.Run(async () =>
        {
            var b = idx % 2 == 0 ? p : new TestBrowser(_b, p.Ip) { CookieValue = p.CookieValue, CsrfToken = p.CsrfToken };
            var rnd = new Random(idx);
            for (var r = 0; r < Rounds; r++)
            {
                switch (rnd.Next(6))
                {
                    case 0: await Hit(b, "list", () => b.Get("/api/assets?pageSize=25")); break;
                    case 1: await Hit(b, "detail", () => b.Get($"/api/assets/{seedAssets[rnd.Next(seedAssets.Count)]}")); break;
                    case 2: await Hit(b, "dashboard", () => b.Get("/api/analytics/overview")); break;
                    case 3: await Hit(b, "summary", () => b.Get("/api/assets/summary")); break;
                    case 4:
                        await Hit(b, "create", async () => { var res = await b.Post("/api/assets", new { name = $"Load {idx}-{r}", categoryId = cat, status = "InStock" }); if (res.StatusCode == HttpStatusCode.Created) Interlocked.Increment(ref created); return res; }); break;
                    default: await Hit(b, "stocktakes", () => b.Get("/api/stocktakes")); break;
                }
            }
        })));
        sw.Stop();

        var sorted = times.OrderBy(t => t).ToList(); var p95 = sorted[(int)(sorted.Count * 0.95)];
        output.WriteLine($"{People} people × {Rounds} requests = {sorted.Count} in {sw.ElapsedMilliseconds} ms · median {sorted[sorted.Count / 2]} ms · p95 {p95} ms · worst {sorted[^1]} ms · created {created}");
        Assert.True(failures.IsEmpty, string.Join(", ", failures.GroupBy(f => f).Select(g => $"{g.Key} ×{g.Count()}")));
        Assert.True(p95 < 5000, $"p95 {p95} ms");
        Assert.Equal(created + 20, await _seed.Db(db => db.Assets.IgnoreQueryFilters().CountAsync(a => a.TenantId == tenant)));      // every asset that was acknowledged exists, none twice
        var tags = await _seed.Db(db => db.Assets.IgnoreQueryFilters().Where(a => a.TenantId == tenant).Select(a => a.Tag).ToListAsync());
        Assert.Equal(tags.Count, tags.Distinct().Count());
    }
}
