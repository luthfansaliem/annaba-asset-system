using System.Net;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Asset emails (PRD CUS-006, NTF-001): the right people are told, nobody is told about their own actions, and emails carry no costs.</summary>
[Collection("db")]
public sealed class AssetNotificationTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "N" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<(TestBrowser b, User u)> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<int> Version(TestBrowser b, Guid id) => (await (await b.Get($"/api/assets/{id}")).Body()).GetProperty("version").GetInt32();
    private async Task<(TestBrowser mgr, User mgrUser, Guid cat, Guid asset)> Setup()
    {
        var (mgr, mu) = await As("asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Mail cat " + Prefix(), codePrefix = Prefix() }));
        var asset = await Created(await mgr.Post("/api/assets", new { name = "Camera Sony", categoryId = cat, status = "InStock", acquisitionCost = 7_777_777m }));
        return (mgr, mu, cat, asset);
    }

    [Fact]
    public async Task The_new_holder_is_emailed_but_nobody_is_emailed_about_handing_something_to_themselves()
    {
        var (mgr, mu, cat, asset) = await Setup(); var (_, holder) = await As("user");
        var due = DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime).AddDays(10);
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{asset}/check-out", new { holderUserId = holder.Id, dueDate = due.ToString("yyyy-MM-dd"), version = await Version(mgr, asset) })).StatusCode);
        var mail = await _seed.Mail.WaitFor(holder.Email, "handed to you");
        Assert.Contains("Camera Sony", mail.Text); Assert.Contains("/my-assets", mail.Text); Assert.Contains(due.ToString("yyyy-MM-dd"), mail.Text);
        Assert.DoesNotContain("7777777", mail.Text + mail.Html); Assert.DoesNotContain("7,777,777", mail.Text + mail.Html);   // no costs in emails

        var second = await Created(await mgr.Post("/api/assets", new { name = "Own laptop", categoryId = cat, status = "InStock" }));
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{second}/check-out", new { holderUserId = mu.Id, version = await Version(mgr, second) })).StatusCode);
        await _seed.Mail.AssertNone(mu.Email);
    }

    [Fact]
    public async Task Approvers_hear_about_requests_and_the_requester_hears_the_decision()
    {
        var (mgr, mu, cat, _) = await Setup(); var (rb, requester) = await As("user");
        await Created(await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = "Field work next week needs one." }));
        var note = await _seed.Mail.WaitFor(mu.Email, "asset request is waiting");
        Assert.Contains(requester.Name, note.Text); Assert.Contains("/asset-requests", note.Text);
        await _seed.Mail.AssertNone(requester.Email);                                                                     // the requester isn't told about their own request

        var id = (await (await rb.Get("/api/asset-requests/mine")).Body())[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{id}/reject", new { note = "No budget this quarter" })).StatusCode);
        var decided = await _seed.Mail.WaitFor(requester.Email, "was rejected");
        Assert.Contains("No budget this quarter", decided.Text);
    }

    [Fact]
    public async Task A_technician_is_emailed_when_work_is_assigned_and_a_disposal_reaches_the_approvers()
    {
        var (mgr, mu, _, asset) = await Setup(); var (_, tech) = await As("technician");
        var wo = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Lens will not focus", assignedTo = tech.Id, priority = "High" }));
        var mail = await _seed.Mail.WaitFor(tech.Email, "was assigned to you");
        Assert.Contains("Lens will not focus", mail.Text); Assert.Contains($"/maintenance/{wo}", mail.Text);

        var (_, fin) = await As("finance_controller");
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{asset}/status", new { to = "PendingDisposal", reason = "Replaced by a newer model", version = await Version(mgr, asset) })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await mgr.Post($"/api/assets/{asset}/disposal", new { kind = "Sold", date = DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime).ToString("yyyy-MM-dd"), proceeds = 1m })).StatusCode);
        var d = await _seed.Mail.WaitFor(fin.Email, "disposal is waiting");
        Assert.Contains("/finance/disposals", d.Text);
        await _seed.Mail.AssertNone(mu.Email);                                                                             // the requester isn't emailed about their own request
    }
}
