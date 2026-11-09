using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Infrastructure.Persistence;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Text search on the administrator logs that are paged by the server: sessions, security events and the e-mail log.</summary>
[Collection("db")]
public sealed class ListSearchTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string U() => Guid.NewGuid().ToString("N")[..10];

    private async Task<TestBrowser> AdminAsync()
    {
        var u = await _seed.UserAsync(role: "super_admin"); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return b;
    }
    private static IEnumerable<JsonElement> Rows(JsonElement page) => page.GetProperty("data").EnumerateArray();

    [Fact]
    public async Task Email_log_search_matches_recipient_or_subject_and_treats_wildcards_literally()
    {
        var tag = U();
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>(); var now = fx.Clock.UtcNow;
            db.OutboxEmails.Add(new OutboxEmail { ToAddress = $"alpha-{tag}@example.com", Subject = $"Welcome {tag}", Text = "", Html = "", CreatedAt = now, NextAttemptAt = now.AddDays(1), SentAt = now });
            db.OutboxEmails.Add(new OutboxEmail { ToAddress = $"beta-{tag}@example.com", Subject = $"Reset {tag}", Text = "", Html = "", CreatedAt = now, NextAttemptAt = now.AddDays(1), SentAt = now });
            await db.SaveChangesAsync();
        }
        var b = await AdminAsync();
        var bySubject = Rows(await (await b.Get($"/api/email-deliveries?q=WELCOME%20{tag}&pageSize=100")).Body()).ToList();
        Assert.Single(bySubject); Assert.Equal($"Welcome {tag}", bySubject[0].GetProperty("subject").GetString());
        var byRecipient = Rows(await (await b.Get($"/api/email-deliveries?q=beta-{tag}&pageSize=100")).Body()).ToList();
        Assert.Single(byRecipient); Assert.Equal($"Reset {tag}", byRecipient[0].GetProperty("subject").GetString());
        var wildcard = Rows(await (await b.Get($"/api/email-deliveries?q=%25&pageSize=100")).Body()).ToList();
        Assert.All(wildcard, r => Assert.True((r.GetProperty("subject").GetString() ?? "").Contains('%') || (r.GetProperty("to").GetString() ?? "").Contains('%'))); // a percent sign is a character, not "match everything"
    }

    [Fact]
    public async Task Security_event_search_matches_type_or_detail()
    {
        var tag = U();
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>(); var now = fx.Clock.UtcNow;
            db.SecurityEvents.Add(new SecurityEvent { Ts = now, Type = "needle.type", Severity = Severity.Low, Detail = $"Something about {tag}" });
            db.SecurityEvents.Add(new SecurityEvent { Ts = now, Type = "other.type", Severity = Severity.Low, Detail = $"Unrelated {tag}" });
            await db.SaveChangesAsync();
        }
        var b = await AdminAsync();
        var byDetail = Rows(await (await b.Get($"/api/security-events?q=ABOUT%20{tag}&pageSize=100")).Body()).ToList();
        Assert.Single(byDetail); Assert.Equal("needle.type", byDetail[0].GetProperty("type").GetString());
        var byType = Rows(await (await b.Get("/api/security-events?q=needle.type&pageSize=100")).Body()).ToList();
        Assert.Contains(byType, r => r.GetProperty("detail").GetString() == $"Something about {tag}");
        Assert.DoesNotContain(byType, r => r.GetProperty("type").GetString() == "other.type");
        Assert.All(Rows(await (await b.Get("/api/security-events?q=%25&pageSize=100")).Body()), r => Assert.True((r.GetProperty("detail").GetString() ?? "").Contains('%') || (r.GetProperty("type").GetString() ?? "").Contains('%'))); // not "match everything"
    }

    [Fact]
    public async Task Session_search_matches_the_person_and_nothing_else()
    {
        var other = await _seed.UserAsync(role: "super_admin"); var ob = TestBrowser.Create(fx.Factory); await ob.LoginAsync(other.Email, Seed.Password);
        var b = await AdminAsync();
        var hit = Rows(await (await b.Get($"/api/sessions?q={Uri.EscapeDataString(other.Email.ToUpperInvariant())}&pageSize=100")).Body()).ToList();
        Assert.NotEmpty(hit); Assert.All(hit, r => Assert.Equal(other.Email, r.GetProperty("userEmail").GetString(), ignoreCase: true));
        Assert.Empty(Rows(await (await b.Get($"/api/sessions?q=no-such-person-{U()}&pageSize=100")).Body()));
    }
}
