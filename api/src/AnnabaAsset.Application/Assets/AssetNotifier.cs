using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Email;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

/// <summary>One document coming up for renewal, as a reminder lists it.</summary>
public sealed record RenewalReminder(string Tag, string Asset, RenewalKind Kind, string? Title, string? Number, DateOnly ExpiresOn, Guid AssetId, Guid? HolderUserId);

/// <summary>
/// Queues the asset emails in the outbox. Called before the change is saved, so the mail and the change commit together (or neither does).
/// A person is never emailed about something they did themselves.
/// </summary>
public sealed class AssetNotifier(IAppDb db, IEmailQueue email, IAppLinks links)
{
    private sealed record Person(string Email, string Name);
    private string Link(string path) => links.Origin.TrimEnd('/') + path;

    private async Task<Person?> OneAsync(Guid userId, CancellationToken ct)
        => await db.Users.AsNoTracking().Where(u => u.Id == userId && u.Status == UserStatus.Active).Select(u => new Person(u.Email, u.Name)).FirstOrDefaultAsync(ct);

    private async Task<List<Person>> WithPermissionAsync(string permission, Guid except, CancellationToken ct)
        => await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId != except && ur.User!.Status == UserStatus.Active && ur.Role!.ArchivedAt == null && ur.Role.Permissions.Any(p => p.PermissionKey == permission))
            .Select(ur => new Person(ur.User!.Email, ur.User.Name)).Distinct().Take(100).ToListAsync(ct);

    public async Task HandedOutAsync(Guid holderId, Guid by, string tag, string asset, DateOnly? due, CancellationToken ct = default)
    {
        if (holderId == by || await OneAsync(holderId, ct) is not { } p) return;
        email.Enqueue(EmailTemplates.AssetHandedOut(p.Email, p.Name, tag, asset, due, Link("/my-assets")));
    }

    /// <summary>Tells the people who manage stocktakes that a scheduled count has started.</summary>
    public async Task StocktakeStartedAsync(string name, int items, Guid id, CancellationToken ct = default)
    {
        foreach (var p in await WithPermissionAsync(Permissions.StocktakeManage, Guid.Empty, ct))
            email.Enqueue(EmailTemplates.StocktakeStarted(p.Email, p.Name, name, items, Link($"/assets/stocktakes/{id}")));
    }

    public async Task RequestSubmittedAsync(Guid requester, string requesterName, string what, string reason, CancellationToken ct = default)
    {
        foreach (var a in await WithPermissionAsync(Permissions.AssetRequestsApprove, requester, ct))
            email.Enqueue(EmailTemplates.AssetRequestSubmitted(a.Email, a.Name, requesterName, what, reason, Link("/asset-requests")));
    }

    public async Task RequestDecidedAsync(Guid requester, bool approved, string what, string? note, CancellationToken ct = default)
    {
        if (await OneAsync(requester, ct) is not { } p) return;
        email.Enqueue(EmailTemplates.AssetRequestDecided(p.Email, p.Name, approved, what, note, Link("/asset-requests")));
    }

    public async Task WorkAssignedAsync(Guid assignee, Guid by, Guid workOrderId, string number, string title, string asset, DateOnly? due, CancellationToken ct = default)
    {
        if (assignee == by || await OneAsync(assignee, ct) is not { } p) return;
        email.Enqueue(EmailTemplates.WorkOrderAssigned(p.Email, p.Name, number, title, asset, due, Link($"/maintenance/{workOrderId}")));
    }

    public async Task DisposalRequestedAsync(Guid requester, string asset, string kind, CancellationToken ct = default)
    {
        foreach (var a in await WithPermissionAsync(Permissions.DisposalApprove, requester, ct))
            email.Enqueue(EmailTemplates.DisposalRequested(a.Email, a.Name, asset, kind, Link("/finance/disposals")));
    }

    /// <summary>
    /// One list to each person who edits assets, and a note to each holder about the documents of the assets they have.
    /// Asset managers who also hold one of the assets get the list only.
    /// </summary>
    public async Task RenewalsDueAsync(List<RenewalReminder> items, DateOnly today, CancellationToken ct = default)
    {
        if (items.Count == 0) return;
        var managers = await WithPermissionAsync(Permissions.AssetsUpdate, Guid.Empty, ct);
        foreach (var m in managers)
            email.Enqueue(EmailTemplates.RenewalsDue(m.Email, m.Name, items, today, Link("/assets/renewals")));
        var managerEmails = managers.Select(m => m.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var byHolder in items.Where(i => i.HolderUserId != null).GroupBy(i => i.HolderUserId!.Value))
        {
            if (await OneAsync(byHolder.Key, ct) is not { } p || managerEmails.Contains(p.Email)) continue;
            foreach (var i in byHolder) email.Enqueue(EmailTemplates.RenewalDueForHolder(p.Email, p.Name, i, today, Link("/my-assets")));
        }
    }

    /// <summary>Tells the people who hand out stock that an item fell below its reorder level (once per fall; it resets when stock is back).</summary>
    public async Task LowStockAsync(string code, string name, decimal onHand, decimal min, string unit, Guid itemId, CancellationToken ct = default)
    {
        foreach (var p in await WithPermissionAsync(Permissions.AssetsAssign, Guid.Empty, ct))
            email.Enqueue(EmailTemplates.LowStock(p.Email, p.Name, code, name, onHand, min, unit, Link($"/stock/{itemId}")));
    }
}
