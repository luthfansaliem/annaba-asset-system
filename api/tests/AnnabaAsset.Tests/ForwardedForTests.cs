using System.Net;
using System.Net.Http.Json;
using AnnabaAsset.Api.Http;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>
/// The client IP (rate limits, audit, sign-in alerts) is read from X-Forwarded-For counted from the right. The UI passes the header on unchanged,
/// so entries a client writes further left must never decide which IP a request is charged to.
/// </summary>
[Collection("db")]
public sealed class ForwardedForTests(PostgresFixture fx)
{
    [Theory]
    [InlineData("203.0.113.9", 1, "203.0.113.9")]
    [InlineData("1.2.3.4, 203.0.113.9", 1, "203.0.113.9")]           // client-written entry on the left is ignored
    [InlineData("1.2.3.4, 5.6.7.8, 203.0.113.9", 1, "203.0.113.9")]
    [InlineData("1.2.3.4, 198.51.100.7, 172.70.1.1", 2, "198.51.100.7")] // CDN in front of the edge proxy
    [InlineData("198.51.100.7", 2, "198.51.100.7")]                    // shorter than the configured hops: the only entry
    [InlineData(" , 203.0.113.9 ", 1, "203.0.113.9")]
    [InlineData("2001:db8::1", 1, "2001:db8::1")]
    public void The_client_ip_is_counted_from_the_right(string header, int hops, string expected)
        => Assert.Equal(IPAddress.Parse(expected), ProxyGateMiddleware.ClientIp(header, hops));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-ip")]
    [InlineData("1.2.3.4, unknown")]
    public void Missing_or_malformed_values_give_no_ip(string? header)
        => Assert.Null(ProxyGateMiddleware.ClientIp(header, 1));

    [Fact]
    public async Task Changing_the_left_part_of_the_header_does_not_escape_the_sign_in_limit_per_ip()
    {
        var http = fx.Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        var realIp = TestBrowser.NewIp();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < AuthService.LoginIpLimit + 3; i++)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email = $"nobody{Guid.NewGuid():N}@example.test", password = "wrong-password-123" }) };
            req.Headers.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey); req.Headers.Add("Origin", ApiFactory.Origin);
            req.Headers.Add("X-Forwarded-For", $"10.{i % 250}.{i % 7}.{i + 1}, {realIp}"); // a new forged address every time, the same real one on the right
            codes.Add((await http.SendAsync(req)).StatusCode);
        }
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);
    }
}
