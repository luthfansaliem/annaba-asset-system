using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>PRD CUS-007: a person can't be erased while equipment is still with them.</summary>
[Collection("db")]
public sealed class OffboardingTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "O" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<(TestBrowser b, User u)> Actor(string role, bool reauth = true)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        if (reauth) await b.Post("/api/auth/reauth", new { password = Seed.Password });
        return (b, u);
    }
    private async Task<int> RunDue() { using var scope = fx.Factory.Services.CreateScope(); return await scope.ServiceProvider.GetRequiredService<AccountClosureService>().RunDueAsync(); }
    private async Task MakeDue(Guid requestId) => await _seed.Db(async db => await db.AccountClosureRequests.IgnoreQueryFilters().Where(x => x.Id == requestId).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExecuteAfter, fx.Clock.UtcNow.AddMinutes(-1))));

    [Fact]
    public async Task Closing_an_account_waits_until_the_person_has_handed_everything_back()
    {
        var (mgr, _) = await Actor("asset_manager", reauth: false); var (admin, _) = await Actor("super_admin"); var (leaver, leaverUser) = await Actor("user");
        var cat = (await (await mgr.Post("/api/asset-categories", new { name = "Off cat", codePrefix = Prefix() })).Body()).GetProperty("id").GetGuid();
        var asset = (await (await mgr.Post("/api/assets", new { name = "Leaver laptop", categoryId = cat, status = "InStock" })).Body()).GetProperty("id").GetGuid();
        async Task<int> V() => (await (await mgr.Get($"/api/assets/{asset}")).Body()).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{asset}/check-out", new { holderUserId = leaverUser.Id, version = await V() })).StatusCode);

        var req = await leaver.Post("/api/me/closure", new { reason = "Leaving the company" }); Assert.Equal(HttpStatusCode.Created, req.StatusCode);
        var id = (await req.Body()).GetProperty("id").GetGuid();
        var refused = await admin.Post($"/api/account-closures/{id}/approve", new { });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode); Assert.Contains("still holds 1 asset", await refused.Content.ReadAsStringAsync());

        // handing it back lets the closure go through
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{asset}/check-in", new { condition = "Good", version = await V() })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Post($"/api/account-closures/{id}/approve", new { })).StatusCode);

        // if something is handed out again during the waiting period, the account is not erased until it is back
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{asset}/check-out", new { holderUserId = leaverUser.Id, version = await V() })).StatusCode);
        await MakeDue(id);
        Assert.Equal(0, await RunDue());
        Assert.Equal(UserStatus.Active, (await _seed.Db(db => db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == leaverUser.Id))).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{asset}/check-in", new { condition = "Good", version = await V() })).StatusCode);
        Assert.Equal(1, await RunDue());
        Assert.Empty(await _seed.Db(db => db.Assets.IgnoreQueryFilters().Where(a => a.HolderUserId == leaverUser.Id).ToListAsync()));
    }
}
