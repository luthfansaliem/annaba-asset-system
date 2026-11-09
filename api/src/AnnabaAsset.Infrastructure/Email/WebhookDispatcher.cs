using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Assets;
using AnnabaAsset.Infrastructure.Persistence;

namespace AnnabaAsset.Infrastructure.Email;

/// <summary>
/// Sends the queued webhook events. Each delivery is signed (<c>X-Annaba-Signature: t=…,v1=hex(HMAC-SHA256(secret, "t.body"))</c>), sent without following redirects,
/// and only to an address that resolves to a public IP at the moment of connecting (so a name that later points inside the network is refused too).
/// Failures are retried with growing pauses; an endpoint that keeps failing is switched off. The receiver's answer body is never read or stored.
/// Several instances can run: a delivery is claimed with one UPDATE … SKIP LOCKED.
/// </summary>
public sealed class WebhookDispatcher(IServiceScopeFactory scopes, IOptions<IntegrationOptions> options, ILogger<WebhookDispatcher> log, IClock clock) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private static readonly int[] BackoffMinutes = [1, 5, 30, 120, 360, 720, 1440];
    private HttpClient? _http;

    private HttpClient Http => _http ??= new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var allowed = options.Value.AllowPrivateTargets ? addresses : addresses.Where(a => !IntegrationService.IsPrivate(a)).ToArray();
            if (allowed.Length == 0) throw new BlockedAddressException();
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(allowed, ctx.DnsEndPoint.Port, ct); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        },
    }) { Timeout = TimeSpan.FromSeconds(Math.Max(2, options.Value.TimeoutSeconds)) };

    private sealed class BlockedAddressException : Exception;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WebhooksEnabled) return;
        var lastPurge = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var worked = await DispatchBatchAsync(stoppingToken);
                if (clock.UtcNow - lastPurge > TimeSpan.FromHours(1)) { await PurgeAsync(stoppingToken); lastPurge = clock.UtcNow; }
                if (worked) continue;
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError("Webhook dispatcher iteration failed ({Error}).", e.GetType().Name); try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { return; } }
        }
    }

    /// <summary>Handles up to ten due deliveries. Returns true when it found any.</summary>
    public async Task<bool> DispatchBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>();
        var secrets = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        var now = clock.UtcNow; var lease = now + Lease; var opt = options.Value;
        var batch = await db.WebhookDeliveries.FromSql($"""
            UPDATE webhook_deliveries SET attempts = attempts + 1, next_attempt_at = {lease}
            WHERE id IN (SELECT id FROM webhook_deliveries WHERE delivered_at IS NULL AND failed_at IS NULL AND next_attempt_at <= {now}
                         ORDER BY next_attempt_at LIMIT 10 FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).IgnoreQueryFilters().AsNoTracking().ToListAsync(ct);
        if (batch.Count == 0) return false;

        foreach (var d in batch)
        {
            var ep = await db.WebhookEndpoints.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.EndpointId, ct);
            if (ep is null) { await FailAsync(db, d.Id, null, "endpoint_gone", ct); continue; }
            if (!ep.Active)
            {
                // paused or switched off: keep the event and look again later (the try does not count), so switching the endpoint back on does not lose it
                await db.WebhookDeliveries.IgnoreQueryFilters().Where(x => x.Id == d.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Attempts, d.Attempts - 1).SetProperty(x => x.NextAttemptAt, clock.UtcNow.AddMinutes(15)), ct);
                continue;
            }
            int? status = null; string? error = null;
            try
            {
                var secret = Encoding.UTF8.GetString(secrets.Unprotect(new ProtectedSecret(ep.SecretCipher, ep.SecretNonce, ep.SecretKeyVersion), ep.Id.ToByteArray()));
                var ts = clock.UtcNow.ToUnixTimeSeconds();
                var sig = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}.{d.PayloadJson}"))).ToLowerInvariant();
                using var req = new HttpRequestMessage(HttpMethod.Post, ep.Url) { Content = new StringContent(d.PayloadJson, Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("X-Annaba-Event", d.EventType);
                req.Headers.TryAddWithoutValidation("X-Annaba-Delivery", d.Id.ToString());
                req.Headers.TryAddWithoutValidation("X-Annaba-Signature", $"t={ts},v1={sig}");
                req.Headers.TryAddWithoutValidation("User-Agent", "AnnabaAsset-Webhooks/1");
                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                status = (int)res.StatusCode;
                if (res.IsSuccessStatusCode)
                {
                    await db.WebhookDeliveries.IgnoreQueryFilters().Where(x => x.Id == d.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DeliveredAt, clock.UtcNow).SetProperty(x => x.LastStatus, status).SetProperty(x => x.LastError, (string?)null).SetProperty(x => x.PayloadJson, ""), ct);
                    if (ep.ConsecutiveFailures > 0) await db.WebhookEndpoints.IgnoreQueryFilters().Where(x => x.Id == ep.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsecutiveFailures, 0), ct);
                    continue;
                }
                error = $"http_{status}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { error = "timeout"; }
            catch (HttpRequestException e) when (e.InnerException is BlockedAddressException) { error = "blocked_address"; }
            catch (HttpRequestException) { error = "connection_failed"; }
            catch (BlockedAddressException) { error = "blocked_address"; }
            catch (Exception e) { error = e.GetType().Name.ToLowerInvariant(); }

            if (error == "blocked_address" || d.Attempts >= Math.Max(1, opt.MaxAttempts))
            {
                await FailAsync(db, d.Id, status, error, ct);
                var failures = ep.ConsecutiveFailures + 1;
                var off = error == "blocked_address" || failures >= Math.Max(1, opt.FailuresToDisable);
                if (off) await db.WebhookEndpoints.IgnoreQueryFilters().Where(x => x.Id == ep.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsecutiveFailures, failures).SetProperty(x => x.Active, false).SetProperty(x => x.DisabledReason, error == "blocked_address" ? "The address is not public." : "Switched off after repeated failures."), ct);
                else await db.WebhookEndpoints.IgnoreQueryFilters().Where(x => x.Id == ep.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsecutiveFailures, failures), ct);
                log.LogWarning("Webhook {Endpoint} delivery {Delivery} failed for good ({Error}).", ep.Id, d.Id, error);
            }
            else
            {
                var wait = TimeSpan.FromMinutes(BackoffMinutes[Math.Min(d.Attempts - 1, BackoffMinutes.Length - 1)]);
                await db.WebhookDeliveries.IgnoreQueryFilters().Where(x => x.Id == d.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextAttemptAt, clock.UtcNow + wait).SetProperty(x => x.LastStatus, status).SetProperty(x => x.LastError, error), ct);
            }
        }
        return true;
    }

    private Task FailAsync(AnnabaAssetDbContext db, Guid id, int? status, string? error, CancellationToken ct)
        => db.WebhookDeliveries.IgnoreQueryFilters().Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.FailedAt, clock.UtcNow).SetProperty(x => x.LastStatus, status).SetProperty(x => x.LastError, error).SetProperty(x => x.PayloadJson, ""), ct);

    private async Task PurgeAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>();
        var cutoff = clock.UtcNow - Retention;
        await db.WebhookDeliveries.IgnoreQueryFilters().Where(x => (x.DeliveredAt != null && x.DeliveredAt < cutoff) || (x.FailedAt != null && x.FailedAt < cutoff) || (x.DeliveredAt == null && x.FailedAt == null && x.CreatedAt < cutoff)).ExecuteDeleteAsync(ct);   // events that waited a week for a paused endpoint are dropped
    }
}
