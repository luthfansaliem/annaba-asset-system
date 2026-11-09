using System.Net;
using System.Text.Json;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>The register's "Held by" and warranty filters, and the list of people who hold something.</summary>
[Collection("db")]
public sealed class AssetFilterTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<HashSet<string>> Names(TestBrowser b, string query)
    {
        var res = await b.Get("/api/assets?pageSize=100&" + query); Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Body()).GetProperty("data").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToHashSet();
    }

    [Fact]
    public async Task Warranty_filter_uses_the_same_day_boundaries_as_the_summary()
    {
        var u = await _seed.UserAsync(role: "asset_manager"); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        var cat = await Created(await b.Post("/api/asset-categories", new { name = "Wty " + Guid.NewGuid().ToString("N")[..6], codePrefix = "W" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant() }));
        async Task Make(string name, DateOnly? until) => await Created(await b.Post("/api/assets", new { name, categoryId = cat, status = "InStock", warrantyUntil = until is { } d ? D(d) : null }));
        await Make("gone", Today.AddDays(-1)); await Make("today", Today); await Make("edge", Today.AddDays(30)); await Make("later", Today.AddDays(31)); await Make("never", null);

        Assert.Equal(new HashSet<string> { "gone" }, await Names(b, $"categoryId={cat}&warranty=expired"));
        Assert.Equal(new HashSet<string> { "today", "edge" }, await Names(b, $"categoryId={cat}&warranty=soon"));
        Assert.Equal(new HashSet<string> { "today", "edge", "later" }, await Names(b, $"categoryId={cat}&warranty=active"));
        Assert.Equal(new HashSet<string> { "never" }, await Names(b, $"categoryId={cat}&warranty=none"));
        Assert.Equal(5, (await Names(b, $"categoryId={cat}")).Count);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await b.Get($"/api/assets?categoryId={cat}&warranty=bogus")).StatusCode); // validation errors are 422 across the API
    }

    [Fact]
    public async Task Held_by_filter_and_the_list_of_current_holders()
    {
        var u = await _seed.UserAsync(role: "asset_manager"); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        var holder = await _seed.UserAsync(role: "user"); var other = await _seed.UserAsync(role: "user");
        var cat = await Created(await b.Post("/api/asset-categories", new { name = "Hld " + Guid.NewGuid().ToString("N")[..6], codePrefix = "H" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant() }));
        var mine = await Created(await b.Post("/api/assets", new { name = "held-by-holder", categoryId = cat, status = "InStock" }));
        await Created(await b.Post("/api/assets", new { name = "in-the-store", categoryId = cat, status = "InStock" }));
        var v = (await (await b.Get($"/api/assets/{mine}")).Body()).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/api/assets/{mine}/check-out", new { holderUserId = holder.Id, condition = "Good", version = v })).StatusCode);

        Assert.Equal(new HashSet<string> { "held-by-holder" }, await Names(b, $"categoryId={cat}&holderId={holder.Id}"));
        Assert.Empty(await Names(b, $"categoryId={cat}&holderId={other.Id}"));

        var current = await (await b.Get("/api/assets/holders/current")).Body();
        var row = current.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == holder.Id);
        Assert.Equal(["id", "name"], row.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray()); // no e-mail address
        Assert.DoesNotContain(current.EnumerateArray(), r => r.GetProperty("id").GetGuid() == other.Id);

        // a plain user cannot read the register, so cannot read this list either
        var plain = await _seed.UserAsync(role: "user"); var pb = TestBrowser.Create(fx.Factory); await pb.LoginAsync(plain.Email, Seed.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await pb.Get("/api/assets/holders/current")).StatusCode);
    }
}
