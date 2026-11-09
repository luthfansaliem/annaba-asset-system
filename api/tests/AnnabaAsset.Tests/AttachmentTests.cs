using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Photos and documents on assets (PRD AST-006): what is accepted, what is refused, who can see it, and how it is served.</summary>
[Collection("db")]
public sealed class AttachmentTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "A" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    // a minimal valid PNG header: signature + IHDR (width x height), then padding
    private static byte[] Png(int w = 64, int h = 64, int pad = 100)
    {
        var b = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        b.AddRange(BitConverter.GetBytes(w).Reverse()); b.AddRange(BitConverter.GetBytes(h).Reverse()); b.AddRange(new byte[] { 8, 6, 0, 0, 0 }); b.AddRange(new byte[pad]); return [.. b];
    }
    private static byte[] Pdf() => Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF");

    private async Task<(TestBrowser b, User u)> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> NewAsset(TestBrowser mgr)
    {
        var cat = (await (await mgr.Post("/api/asset-categories", new { name = "File cat " + Prefix(), codePrefix = Prefix() })).Body()).GetProperty("id").GetGuid();
        var res = await mgr.Post("/api/assets", new { name = "Asset with files", categoryId = cat }); Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static Task<HttpResponseMessage> Upload(TestBrowser b, Guid asset, byte[] bytes, string name, string? type = null, string? description = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/assets/{asset}/files?name={Uri.EscapeDataString(name)}{(description is null ? "" : "&description=" + Uri.EscapeDataString(description))}") { Content = new ByteArrayContent(bytes) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(type ?? "application/octet-stream");
        return Send(b, req);
    }
    private static async Task<HttpResponseMessage> Send(TestBrowser b, HttpRequestMessage req)
    {
        req.Headers.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey); req.Headers.Add("X-Forwarded-For", b.Ip); req.Headers.Add("Origin", ApiFactory.Origin);
        if (b.CookieValue is not null) req.Headers.Add("Cookie", $"sid={b.CookieValue}");
        if (b.CsrfToken is not null && req.Method != HttpMethod.Get) req.Headers.Add("X-CSRF-Token", b.CsrfToken);
        return await b.Http.SendAsync(req);
    }

    [Fact]
    public async Task Photos_and_documents_are_accepted_by_their_contents_and_the_first_photo_becomes_the_cover()
    {
        var (mgr, _) = await As("asset_manager"); var asset = await NewAsset(mgr);
        var p1 = await Upload(mgr, asset, Png(), "front.png", "image/png"); Assert.Equal(HttpStatusCode.Created, p1.StatusCode);
        var p1b = await p1.Body(); Assert.Equal("Photo", p1b.GetProperty("kind").GetString()); Assert.True(p1b.GetProperty("isPrimary").GetBoolean()); Assert.Equal("image/png", p1b.GetProperty("contentType").GetString());
        var p2 = await Upload(mgr, asset, Png(80, 80), "back.PNG", null, "Rear panel"); Assert.Equal(HttpStatusCode.Created, p2.StatusCode);
        var p2b = await p2.Body(); Assert.False(p2b.GetProperty("isPrimary").GetBoolean());
        var doc = await Upload(mgr, asset, Pdf(), "invoice.pdf"); Assert.Equal(HttpStatusCode.Created, doc.StatusCode);
        var docb = await doc.Body(); Assert.Equal("Document", docb.GetProperty("kind").GetString());

        // the asset shows its cover, and cover can move
        var detail = await (await mgr.Get($"/api/assets/{asset}")).Body();
        Assert.Equal(p1b.GetProperty("id").GetGuid(), detail.GetProperty("photoId").GetGuid());
        var second = p2b.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/files/{second}/cover", new { })).StatusCode);
        Assert.Equal(second, (await (await mgr.Get($"/api/assets/{asset}")).Body()).GetProperty("photoId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/files/{docb.GetProperty("id").GetGuid()}/cover", new { })).StatusCode); // only a photo can be the cover
        var list = (await (await mgr.Get($"/api/assets/{asset}/files")).Body()).EnumerateArray().ToList();
        Assert.Equal(3, list.Count); Assert.Single(list, f => f.GetProperty("isPrimary").GetBoolean());
        var listJson = (await (await mgr.Get($"/api/assets/{asset}/files")).Content.ReadAsStringAsync()); Assert.DoesNotContain("bytes", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("photoId", (await (await mgr.Get("/api/assets?pageSize=100")).Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Files_that_are_not_what_they_claim_or_are_too_big_are_refused()
    {
        var (mgr, _) = await As("asset_manager"); var asset = await NewAsset(mgr);
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"), "photo.png", "image/png")).StatusCode);   // wrong contents for an image name
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Png(), "evil.html", "text/html")).StatusCode);                                                           // type not allowed
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Png(), "evil.svg", "image/svg+xml")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Encoding.ASCII.GetBytes("MZ-not-a-pdf"), "invoice.pdf", "application/pdf")).StatusCode);                  // pdf name, other bytes
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Pdf(), "noextension")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Pdf(), "")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, [], "empty.png")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Png(5, 5), "tiny.png")).StatusCode);                                                                       // not a real picture size
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Png(pad: 6 * 1024 * 1024), "huge.png")).StatusCode);                                                       // over the photo limit
        Assert.Equal((HttpStatusCode)422, (await Upload(mgr, asset, Pdf(), "ok.pdf", null, new string('x', 300))).StatusCode);                                                 // description too long
        // an oversized body is refused outright
        var big = await Upload(mgr, asset, new byte[11 * 1024 * 1024], "big.pdf");
        Assert.True(big.StatusCode is (HttpStatusCode)422 or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, big.StatusCode.ToString());
        Assert.Empty((await (await mgr.Get($"/api/assets/{asset}/files")).Body()).EnumerateArray());
    }

    [Fact]
    public async Task Names_are_cleaned_and_downloads_are_served_safely()
    {
        var (mgr, _) = await As("asset_manager"); var asset = await NewAsset(mgr);
        var up = await Upload(mgr, asset, Pdf(), "..\\..\\etc/passwd/../Invoice <2026>.pdf"); Assert.Equal(HttpStatusCode.Created, up.StatusCode);
        var item = await up.Body(); Assert.Equal("Invoice 2026.pdf", item.GetProperty("fileName").GetString());
        var id = item.GetProperty("id").GetGuid();
        var dl = await mgr.Get($"/api/files/{id}");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode); Assert.Equal("application/pdf", dl.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", dl.Content.Headers.ContentDisposition!.DispositionType); Assert.Contains("Invoice", dl.Content.Headers.ContentDisposition.FileName);
        Assert.Equal("nosniff", dl.Headers.GetValues("X-Content-Type-Options").Single()); Assert.Contains("sandbox", dl.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(Pdf(), await dl.Content.ReadAsByteArrayAsync());

        var ph = (await (await Upload(mgr, asset, Png(), "pic.jpg", "text/html")).Body()).GetProperty("id").GetGuid();                                // a .jpg name with PNG bytes: served as what it really is
        var pd = await mgr.Get($"/api/files/{ph}"); Assert.Equal("image/png", pd.Content.Headers.ContentType!.MediaType); Assert.Null(pd.Content.Headers.ContentDisposition?.DispositionType == "attachment" ? "x" : null);
    }

    [Fact]
    public async Task Only_the_right_people_can_add_see_or_remove_files_and_removal_keeps_a_cover()
    {
        var (mgr, _) = await As("asset_manager"); var (cust, _) = await As("asset_custodian"); var (plain, _) = await As("user"); var (audit, _) = await As("security_auditor");
        var asset = await NewAsset(mgr);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(plain, asset, Pdf(), "a.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(audit, asset, Pdf(), "a.pdf")).StatusCode);                                            // read-only role
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get($"/api/assets/{asset}/files")).StatusCode);
        var a = (await (await Upload(cust, asset, Png(), "one.png")).Body()).GetProperty("id").GetGuid();
        var b = (await (await Upload(cust, asset, Png(70, 70), "two.png")).Body()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await audit.Get($"/api/files/{a}")).StatusCode);                                                           // read access
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get($"/api/files/{a}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await audit.SendAsync(HttpMethod.Delete, $"/api/files/{a}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cust.SendAsync(HttpMethod.Delete, $"/api/files/{a}")).StatusCode);                                // removing the cover passes it on
        Assert.Equal(b, (await (await mgr.Get($"/api/assets/{asset}")).Body()).GetProperty("photoId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await mgr.Get($"/api/files/{a}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mgr.Get($"/api/files/{Guid.NewGuid()}")).StatusCode);
        var events = (await (await mgr.Get($"/api/assets/{asset}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToList();
        Assert.Contains("file_added", events); Assert.Contains("file_removed", events);

        // archived assets take no new files
        await mgr.Post($"/api/assets/{asset}/archive", new { reason = "Scrapped" });
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(mgr, asset, Pdf(), "late.pdf")).StatusCode);
    }

    [Fact]
    public async Task Another_organisation_cannot_reach_the_files()
    {
        var (mgr, _) = await As("asset_manager"); var asset = await NewAsset(mgr);
        var id = (await (await Upload(mgr, asset, Pdf(), "secret.pdf")).Body()).GetProperty("id").GetGuid();
        var other = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = other, Slug = "at" + other.ToString("N")[..8], Name = "Other", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, other, fx.Clock.UtcNow); return 0; });
        var email = $"at{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var role = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(db.Roles).Where(r => r.TenantId == other && r.Key == "asset_manager"));
            var u = new User { TenantId = other, Email = email, Name = "Other Manager", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var theirs = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await theirs.LoginAsync(email, Seed.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/files/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/assets/{asset}/files")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(theirs, asset, Pdf(), "x.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.SendAsync(HttpMethod.Delete, $"/api/files/{id}")).StatusCode);
    }
}
