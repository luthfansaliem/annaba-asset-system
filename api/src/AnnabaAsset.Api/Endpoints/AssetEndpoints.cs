using AnnabaAsset.Api.Http;
using AnnabaAsset.Application.Assets;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Api.Endpoints;

/// <summary>Asset register + master data (docs/asset-management/05-design-phase1.md §3). Every route names its permission; deny by default.</summary>
public static class AssetEndpoints
{
    public static void MapAssets(this IEndpointRouteBuilder app)
    {
        MapMaster(app);
        MapRequests(app);
        MapStocktakes(app);
        MapMaintenance(app);
        MapFinance(app);
        MapReports(app);
        MapAnalytics(app);
        MapFiles(app);
        MapFuel(app);

        var g = app.MapGroup("/api/assets");
        g.MapGet("/", async (string? q, Guid? categoryId, string? status, Guid? locationId, Guid? costCenterId, bool? archived, string? sort, int? page, int? pageSize, Guid? parentId, Guid? holderId, string? warranty, AssetService svc, HttpContext ctx)
            => Results.Ok(await svc.ListAsync(new AssetQuery(q, categoryId, status, locationId, costCenterId, archived ?? false, sort, page ?? 1, pageSize ?? 25, parentId, HolderUserId: holderId, Warranty: warranty), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapPost("/bulk", async (BulkCreateAssets body, AssetService svc, HttpContext ctx) => Results.Ok(await svc.BulkCreateAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsCreate);
        g.MapGet("/summary", async (AssetService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/export", async (string? q, Guid? categoryId, string? status, Guid? locationId, Guid? costCenterId, bool? archived, Guid? holderId, string? warranty, AssetImportService svc, HttpContext ctx) =>
        {
            var csv = await svc.ExportAsync(new AssetQuery(q, categoryId, status, locationId, costCenterId, archived ?? false, "tag", 1, 100, HolderUserId: holderId, Warranty: warranty), ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"assets-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequirePermission(Permissions.AssetsExport);
        g.MapPost("/import", async (ImportAssetsRequest body, AssetImportService svc, HttpContext ctx)
            => Results.Ok(await svc.ImportAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsImport);
        g.MapGet("/{id:guid}", async (Guid id, AssetService svc, HttpContext ctx) => Results.Ok(await svc.GetAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/by-tag/{tag}", async (string tag, AssetService svc, HttpContext ctx) => Results.Ok(await svc.GetByTagAsync(tag, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/{id:guid}/events", async (Guid id, AssetService svc, HttpContext ctx) => Results.Ok(await svc.EventsAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapPost("/", async (SaveAsset body, AssetService svc, HttpContext ctx) =>
        {
            var a = await svc.CreateAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.Created($"/api/assets/{a.Id}", a);
        }).RequirePermission(Permissions.AssetsCreate);
        g.MapPut("/{id:guid}", async (Guid id, SaveAsset body, AssetService svc, HttpContext ctx)
            => Results.Ok(await svc.UpdateAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsUpdate);
        // custody and lifecycle (slice 2.x)
        g.MapGet("/holders", async (string? q, AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.HoldersAsync(q, ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        g.MapGet("/{id:guid}/identifiers", async (Guid id, AssetIdentifierService svc, HttpContext ctx) => Results.Ok(await svc.ListAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapPost("/{id:guid}/identifiers", async (Guid id, PairTag body, AssetIdentifierService svc, HttpContext ctx)
            => Results.Ok(await svc.PairAsync(id, body.Epc, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsUpdate);
        g.MapPost("/{id:guid}/identifiers/{identifierId:guid}/retire", async (Guid id, Guid identifierId, AssetIdentifierService svc, HttpContext ctx) =>
        {
            await svc.RetireAsync(id, identifierId, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsUpdate);
        g.MapPost("/identifiers/import", async (PairImport body, AssetIdentifierService svc, HttpContext ctx)
            => Results.Ok(await svc.ImportAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsImport);
        // vehicles and other metered assets: odometer / hour meter (the holder may record too, the service checks), documents with an end date
        g.MapGet("/{id:guid}/meter", async (Guid id, AssetMeterService svc, HttpContext ctx) => Results.Ok(await svc.GetAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        g.MapPost("/{id:guid}/meter", async (Guid id, RecordReading body, AssetMeterService svc, HttpContext ctx)
            => Results.Ok(await svc.RecordAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequireAuthorization();
        g.MapGet("/{id:guid}/renewals", async (Guid id, AssetRenewalService svc, HttpContext ctx) => Results.Ok(await svc.ListAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapPost("/{id:guid}/renewals", async (Guid id, SaveRenewal body, AssetRenewalService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/assets/{id}/renewals", r);
        }).RequirePermission(Permissions.AssetsUpdate);
        g.MapPut("/{id:guid}/renewals/{renewalId:guid}", async (Guid id, Guid renewalId, SaveRenewal body, AssetRenewalService svc, HttpContext ctx)
            => Results.Ok(await svc.UpdateAsync(id, renewalId, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsUpdate);
        g.MapPost("/{id:guid}/renewals/{renewalId:guid}/remove", async (Guid id, Guid renewalId, RemoveRenewal body, AssetRenewalService svc, HttpContext ctx) =>
        {
            await svc.RemoveAsync(id, renewalId, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsUpdate);
        // consumables (ATK, APD, mess supplies): permissions reuse the asset ones, see StockService
        var st = app.MapGroup("/api/stock");
        st.MapGet("/items", async (string? q, string? group, bool? low, bool? archived, int? page, int? pageSize, StockService svc, HttpContext ctx)
            => Results.Ok(await svc.ListAsync(q, group, low ?? false, archived ?? false, page ?? 1, pageSize ?? 50, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        st.MapGet("/summary", async (StockService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        st.MapGet("/items/{id:guid}", async (Guid id, StockService svc, HttpContext ctx) => Results.Ok(await svc.GetAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        st.MapPost("/items", async (SaveStockItem body, StockService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateItemAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/stock/items/{r.Item.Id}", r);
        }).RequirePermission(Permissions.AssetMasterManage);
        st.MapPut("/items/{id:guid}", async (Guid id, SaveStockItem body, StockService svc, HttpContext ctx) => Results.Ok(await svc.UpdateItemAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        st.MapPost("/items/{id:guid}/archive", async (Guid id, StockService svc, HttpContext ctx) => { await svc.ArchiveItemAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        st.MapPost("/items/{id:guid}/restore", async (Guid id, StockService svc, HttpContext ctx) => { await svc.ArchiveItemAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        st.MapPost("/receive", async (ReceiveStock body, StockService svc, HttpContext ctx) => Results.Ok(await svc.ReceiveAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        st.MapPost("/issue", async (IssueStock body, StockService svc, HttpContext ctx) => Results.Ok(await svc.IssueAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        st.MapPost("/transfer", async (TransferStock body, StockService svc, HttpContext ctx) => Results.Ok(await svc.TransferAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        st.MapPost("/adjust", async (AdjustStock body, StockService svc, HttpContext ctx) => Results.Ok(await svc.AdjustAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.StocktakeManage);
        app.MapGet("/api/me/stock-issues", async (StockService svc, HttpContext ctx) => Results.Ok(await svc.MineAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        var rn = app.MapGroup("/api/renewals");
        rn.MapGet("/", async (string? view, string? kind, string? q, int? page, int? pageSize, AssetRenewalService svc, HttpContext ctx)
            => Results.Ok(await svc.SearchAsync(view, kind, q, page ?? 1, pageSize ?? 50, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        rn.MapGet("/summary", async (AssetRenewalService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        rn.MapPost("/remind", async (AssetRenewalService svc, HttpContext ctx) => Results.Ok(new { reminded = await svc.RemindDueAsync(false, ctx.RequestAborted) })).RequirePermission(Permissions.AssetsUpdate);
        g.MapGet("/holders/current", async (AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.CurrentHoldersAsync(ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/{id:guid}/finance", async (Guid id, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.AssetAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapPut("/{id:guid}/finance/fiscal", async (Guid id, SaveFiscal body, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.SetFiscalAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.FinanceManage);
        g.MapGet("/{id:guid}/finance/adjustments", async (Guid id, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.AdjustmentsForAssetAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapPost("/{id:guid}/finance/adjustments", async (Guid id, SaveAdjustment body, FinanceService svc, HttpContext ctx) =>
        {
            var r = await svc.PostAdjustmentAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/assets/{id}/finance/adjustments", r);
        }).RequirePermission(Permissions.FinanceManage);
        g.MapPut("/{id:guid}/finance", async (Guid id, SavePolicy body, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.SetPolicyAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.FinanceManage);
        g.MapPost("/{id:guid}/disposal", async (Guid id, RequestDisposal body, FinanceService svc, HttpContext ctx) =>
        {
            var r = await svc.RequestDisposalAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created("/api/disposals", r);
        }).RequirePermission(Permissions.DisposalRequest);
        g.MapGet("/{id:guid}/assignments", async (Guid id, AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.HistoryAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/{id:guid}/next-statuses", async (Guid id, AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.NextStatusesAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapPost("/{id:guid}/check-out", async (Guid id, CheckOutRequest body, AssetCustodyService svc, HttpContext ctx)
            => Results.Ok(await svc.CheckOutAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        g.MapPost("/{id:guid}/check-in", async (Guid id, CheckInRequest body, AssetCustodyService svc, HttpContext ctx) =>
        {
            await svc.CheckInAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsAssign);
        g.MapPost("/{id:guid}/transfer", async (Guid id, TransferRequest body, AssetCustodyService svc, HttpContext ctx)
            => Results.Ok(await svc.TransferAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsAssign);
        app.MapGet("/api/assignments/{id:guid}/receipt", async (Guid id, AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.ReceiptAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        app.MapPost("/api/assignments/{id:guid}/acknowledge", async (Guid id, AssetCustodyService svc, HttpContext ctx) =>
        {
            await svc.AcknowledgeAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequireAuthorization();
        g.MapPost("/{id:guid}/status", async (Guid id, TransitionRequest body, AssetCustodyService svc, HttpContext ctx) =>
        {
            await svc.TransitionAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsUpdate);
        app.MapGet("/api/me/assets", async (AssetCustodyService svc, HttpContext ctx) => Results.Ok(await svc.MineAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        g.MapPost("/{id:guid}/archive", async (Guid id, ArchiveRequest? body, AssetService svc, HttpContext ctx) =>
        {
            await svc.SetArchivedAsync(id, true, body?.Reason, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsDelete);
        g.MapPost("/{id:guid}/restore", async (Guid id, AssetService svc, HttpContext ctx) =>
        {
            await svc.SetArchivedAsync(id, false, null, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsDelete);
    }

    private static void MapFiles(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/assets/{id:guid}/files", async (Guid id, AttachmentService svc, HttpContext ctx) => Results.Ok(await svc.ListAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        app.MapPost("/api/assets/{id:guid}/files", async (Guid id, string? name, string? description, AttachmentService svc, HttpContext ctx) =>
        {
            // cap at the socket before anything is buffered; the loop enforces the same limit on every host
            var max = AttachmentService.DocumentMaxBytes;
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } cap) cap.MaxRequestBodySize = max + 1;
            using var ms = new MemoryStream(); var buf = new byte[32 * 1024]; int n;
            while ((n = await ctx.Request.Body.ReadAsync(buf, ctx.RequestAborted)) > 0)
            {
                if (ms.Length + n > max) throw DomainException.Validation("The file is too large.", new Dictionary<string, string> { ["file"] = "The file must be 10 MB or smaller." });
                ms.Write(buf, 0, n);
            }
            var r = await svc.UploadAsync(id, name, description, ms.ToArray(), ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.Created($"/api/files/{r.Id}", r);
        }).RequirePermission(Permissions.AssetsUpdate);
        // always an exact type, never sniffed or rendered as a page; documents download instead of opening
        app.MapGet("/api/files/{id:guid}", async (Guid id, AttachmentService svc, HttpContext ctx) =>
        {
            var f = await svc.GetAsync(id, ctx.RequestAborted);
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox"; ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers.ETag = f.ETag; ctx.Response.Headers.CacheControl = "private, max-age=300";
            return f.Inline ? Results.File(f.Bytes, f.ContentType) : Results.File(f.Bytes, f.ContentType, f.FileName);
        }).RequirePermission(Permissions.AssetsRead);
        app.MapPost("/api/files/{id:guid}/cover", async (Guid id, AttachmentService svc, HttpContext ctx) => { await svc.SetPrimaryAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetsUpdate);
        app.MapDelete("/api/files/{id:guid}", async (Guid id, AttachmentService svc, HttpContext ctx) => { await svc.DeleteAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetsUpdate);
    }

    /// <summary>
    /// Fuel (BBM) per vehicle. Logging and reading a vehicle's own log are checked by the service (the holder, or the people who manage, hand out or maintain assets);
    /// the list across vehicles needs assets.read, voiding needs assets.update. Vehicle bookings live in the GA helpdesk app, not here.
    /// </summary>
    private static void MapFuel(IEndpointRouteBuilder app)
    {
        var v = app.MapGroup("/api/assets");
        v.MapGet("/{id:guid}/fuel", async (Guid id, FuelService svc, HttpContext ctx) => Results.Ok(await svc.LogAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        v.MapPost("/{id:guid}/fuel", async (Guid id, AddFuel body, FuelService svc, HttpContext ctx) =>
        {
            var r = await svc.AddAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/fuel/{r.Id}", r);
        }).RequireAuthorization();

        var f = app.MapGroup("/api/fuel");
        f.MapGet("/", async (Guid? assetId, DateOnly? from, DateOnly? to, int? page, int? pageSize, FuelService svc, HttpContext ctx)
            => Results.Ok(await svc.SearchAsync(assetId, from, to, page ?? 1, pageSize ?? 50, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        f.MapPost("/{id:guid}/receipt", async (Guid id, string? name, FuelService svc, HttpContext ctx) =>
        {
            // same cap at the socket as asset files
            var max = AttachmentService.DocumentMaxBytes;
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } cap) cap.MaxRequestBodySize = max + 1;
            using var ms = new MemoryStream(); var buf = new byte[32 * 1024]; int n;
            while ((n = await ctx.Request.Body.ReadAsync(buf, ctx.RequestAborted)) > 0)
            {
                if (ms.Length + n > max) throw DomainException.Validation("The file is too large.", new Dictionary<string, string> { ["file"] = "The file must be 10 MB or smaller." });
                ms.Write(buf, 0, n);
            }
            return Results.Ok(await svc.AttachReceiptAsync(id, name, ms.ToArray(), ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted));
        }).RequireAuthorization();
        f.MapGet("/{id:guid}/receipt", async (Guid id, FuelService svc, HttpContext ctx) =>
        {
            var file = await svc.ReceiptAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted);
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox"; ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers.CacheControl = "private, max-age=300";
            return file.Inline ? Results.File(file.Bytes, file.ContentType) : Results.File(file.Bytes, file.ContentType, file.FileName);
        }).RequireAuthorization();
        f.MapPost("/{id:guid}/void", async (Guid id, VoidFuel body, FuelService svc, HttpContext ctx) =>
        {
            await svc.VoidAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsUpdate);
    }

    private static void MapAnalytics(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/analytics");
        g.MapGet("/overview", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.OverviewAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        g.MapGet("/register", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.RegisterAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/custody", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.CustodyAsync(ctx.RequestAborted))).RequirePermission(Permissions.AssetsRead);
        g.MapGet("/stocktake", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.StocktakeAsync(ctx.RequestAborted))).RequirePermission(Permissions.StocktakeRead);
        g.MapGet("/maintenance", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.MaintenanceAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceRead);
        g.MapGet("/finance", async (AnalyticsService svc, HttpContext ctx) => Results.Ok(await svc.FinanceAsync(ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
    }

    private static void MapReports(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/reports");
        g.MapGet("/", async (ReportService svc, AuthorizationService authz, HttpContext ctx) =>
            Results.Ok(svc.List((await authz.GetEffectivePermissionsAsync(ctx.RequirePrincipal().UserId, ctx.RequestAborted)).Contains(Permissions.AssetsViewCost)))).RequirePermission(Permissions.ReportsRead);
        g.MapGet("/{key}", async (string key, string? days, string? from, string? to, ReportService svc, HttpContext ctx)
            => Results.Ok(await svc.RunAsync(key, days, from, to, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.ReportsRead);
        g.MapGet("/{key}/csv", async (string key, string? days, string? from, string? to, ReportService svc, HttpContext ctx) =>
        {
            var csv = await svc.CsvAsync(key, days, from, to, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"{key}-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequirePermission(Permissions.ReportsExport);
    }

    private static void MapFinance(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/finance");
        g.MapGet("/settings", async (FinanceService svc, HttpContext ctx) => Results.Ok(await svc.SettingsAsync(ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapPut("/settings", async (SaveFinanceSettings body, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.SaveSettingsAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.FinanceManage);
        g.MapGet("/summary", async (FinanceService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapGet("/depreciation", async (DateOnly? period, string? q, int? page, int? pageSize, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.EntriesAsync(period, q, page ?? 1, pageSize ?? 25, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapGet("/depreciation/export", async (DateOnly? period, FinanceService svc, HttpContext ctx) =>
        {
            var csv = await svc.ExportAsync(period, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"depreciation-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequirePermission(Permissions.FinanceRead);
        g.MapPost("/depreciation/run", async (RunRequest body, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.RunAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.FinanceManage);
        g.MapGet("/periods", async (FinanceService svc, HttpContext ctx) => Results.Ok(await svc.PeriodsAsync(ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapGet("/fiscal", async (int? year, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.FiscalReportAsync(year, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapGet("/fiscal/export", async (int? year, FinanceService svc, HttpContext ctx) =>
        {
            var csv = await svc.FiscalExportAsync(year, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"fiscal-depreciation-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequirePermission(Permissions.FinanceRead);
        g.MapGet("/adjustments", async (DateOnly? period, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.AdjustmentsForPeriodAsync(period, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        g.MapPost("/periods/{period}/close", async (DateOnly period, FinanceService svc, HttpContext ctx) => { await svc.ClosePeriodAsync(period, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.FinanceManage);

        var d = app.MapGroup("/api/disposals");
        d.MapGet("/", async (string? status, int? page, int? pageSize, FinanceService svc, HttpContext ctx) => Results.Ok(await svc.DisposalsAsync(status, page ?? 1, pageSize ?? 25, ctx.RequestAborted))).RequirePermission(Permissions.FinanceRead);
        d.MapPost("/{id:guid}/approve", async (Guid id, DecideDisposal? body, FinanceService svc, HttpContext ctx) => { await svc.DecideDisposalAsync(id, true, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.DisposalApprove);
        d.MapPost("/{id:guid}/reject", async (Guid id, DecideDisposal? body, FinanceService svc, HttpContext ctx) => { await svc.DecideDisposalAsync(id, false, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.DisposalApprove);
    }

    private static void MapMaintenance(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/work-orders");
        g.MapGet("/", async (string? view, Guid? assetId, bool? mine, string? q, int? page, int? pageSize, MaintenanceService svc, HttpContext ctx)
            => Results.Ok(await svc.ListAsync(view, assetId, mine ?? false, q, page ?? 1, pageSize ?? 25, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceRead);
        g.MapGet("/assignees", async (MaintenanceService svc, HttpContext ctx) => Results.Ok(await svc.AssigneesAsync(ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceManage);
        g.MapGet("/summary", async (MaintenanceService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceRead);
        g.MapGet("/{id:guid}", async (Guid id, MaintenanceService svc, HttpContext ctx) => Results.Ok(await svc.GetAsync(id, ctx.RequirePrincipal(), ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceRead);
        g.MapPost("/", async (CreateWorkOrder body, MaintenanceService svc, HttpContext ctx) =>
        {
            var w = await svc.CreateAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/work-orders/{w.Id}", w);
        }).RequirePermission(Permissions.MaintenanceManage);
        g.MapPost("/{id:guid}/assign", async (Guid id, AssignWorkOrder body, MaintenanceService svc, HttpContext ctx) => { await svc.AssignAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceManage);
        g.MapPost("/{id:guid}/start", async (Guid id, MaintenanceService svc, HttpContext ctx) => { await svc.StartAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceExecute);
        g.MapPut("/{id:guid}/checklist", async (Guid id, SetChecklist body, MaintenanceService svc, HttpContext ctx) => { await svc.SetChecklistAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceExecute);
        g.MapPost("/{id:guid}/complete", async (Guid id, CompleteWorkOrder body, MaintenanceService svc, HttpContext ctx) => { await svc.CompleteAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceExecute);
        g.MapPost("/{id:guid}/costs", async (Guid id, AddCost body, MaintenanceService svc, HttpContext ctx) => { await svc.AddCostAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceExecute);
        g.MapPost("/{id:guid}/close", async (Guid id, MaintenanceService svc, HttpContext ctx) => { await svc.CloseAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceManage);
        g.MapPost("/{id:guid}/cancel", async (Guid id, CancelWorkOrder body, MaintenanceService svc, HttpContext ctx) => { await svc.CancelAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.MaintenanceManage);

        var s = app.MapGroup("/api/maintenance-schedules");
        s.MapGet("/", async (Guid? assetId, MaintenanceService svc, HttpContext ctx) => Results.Ok(await svc.SchedulesAsync(assetId, ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceRead);
        s.MapPost("/", async (SaveSchedule body, MaintenanceService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateScheduleAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/maintenance-schedules/{r.Id}", r);
        }).RequirePermission(Permissions.MaintenanceManage);
        s.MapPut("/{id:guid}", async (Guid id, SaveSchedule body, MaintenanceService svc, HttpContext ctx) => Results.Ok(await svc.UpdateScheduleAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.MaintenanceManage);
        s.MapPost("/generate", async (MaintenanceService svc, HttpContext ctx) => Results.Ok(new { created = await svc.GenerateDueAsync(false, ctx.RequestAborted) })).RequirePermission(Permissions.MaintenanceManage);
    }

    private static void MapStocktakes(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/stocktakes");
        g.MapGet("/", async (StocktakeService svc, HttpContext ctx) => Results.Ok(await svc.ListAsync(ctx.RequestAborted))).RequirePermission(Permissions.StocktakeRead);
        g.MapGet("/{id:guid}", async (Guid id, StocktakeService svc, HttpContext ctx) => Results.Ok(await svc.SummaryAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.StocktakeRead);
        g.MapGet("/{id:guid}/items", async (Guid id, string? filter, string? q, int? page, int? pageSize, StocktakeService svc, HttpContext ctx)
            => Results.Ok(await svc.ItemsAsync(id, filter, q, page ?? 1, pageSize ?? 25, ctx.RequestAborted))).RequirePermission(Permissions.StocktakeRead);
        g.MapGet("/{id:guid}/export", async (Guid id, StocktakeService svc, HttpContext ctx) =>
        {
            var csv = await svc.ExportAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted);
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"stocktake-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequirePermission(Permissions.StocktakeRead);
        g.MapPost("/", async (StartStocktake body, StocktakeService svc, HttpContext ctx) =>
        {
            var s = await svc.StartAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/stocktakes/{s.Id}", s);
        }).RequirePermission(Permissions.StocktakeManage);
        var sch = app.MapGroup("/api/stocktake-schedules");
        sch.MapGet("/", async (StocktakeService svc, HttpContext ctx) => Results.Ok(await svc.SchedulesAsync(ctx.RequestAborted))).RequirePermission(Permissions.StocktakeRead);
        sch.MapPost("/", async (SaveStocktakeSchedule body, StocktakeService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateScheduleAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created("/api/stocktake-schedules", r);
        }).RequirePermission(Permissions.StocktakeManage);
        sch.MapPut("/{id:guid}", async (Guid id, SaveStocktakeSchedule body, StocktakeService svc, HttpContext ctx) => Results.Ok(await svc.UpdateScheduleAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.StocktakeManage);
        sch.MapDelete("/{id:guid}", async (Guid id, StocktakeService svc, HttpContext ctx) => { await svc.DeleteScheduleAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.StocktakeManage);
        sch.MapPost("/run", async (StocktakeService svc, HttpContext ctx) => Results.Ok(new { started = await svc.RunDueAsync(false, ctx.RequestAborted) })).RequirePermission(Permissions.StocktakeManage);
        g.MapPost("/{id:guid}/count", async (Guid id, CountRequest body, StocktakeService svc, HttpContext ctx)
            => Results.Ok(await svc.CountAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.StocktakeCount);
        g.MapPost("/{id:guid}/count-batch", async (Guid id, CountBatchRequest body, StocktakeService svc, HttpContext ctx)
            => Results.Ok(await svc.CountBatchAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.StocktakeCount);
        g.MapPost("/{id:guid}/finish-counting", async (Guid id, StocktakeService svc, HttpContext ctx)
            => Results.Ok(new { missing = await svc.MarkRemainingMissingAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted) })).RequirePermission(Permissions.StocktakeManage);
        g.MapPost("/{id:guid}/items/{itemId:guid}/resolve", async (Guid id, Guid itemId, ResolveRequest body, StocktakeService svc, HttpContext ctx) =>
        {
            await svc.ResolveAsync(id, itemId, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.StocktakeManage);
        g.MapPost("/{id:guid}/close", async (Guid id, StocktakeService svc, HttpContext ctx) =>
        {
            await svc.CloseAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.StocktakeManage);
    }

    private static void MapRequests(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/asset-requests");
        // self-service: anyone signed in
        g.MapGet("/categories", async (AssetRequestService svc, HttpContext ctx) => Results.Ok(await svc.CategoriesAsync(ctx.RequestAborted))).RequireAuthorization();
        g.MapGet("/mine", async (AssetRequestService svc, HttpContext ctx) => Results.Ok(await svc.MineAsync(ctx.RequirePrincipal(), ctx.RequestAborted))).RequireAuthorization();
        g.MapPost("/", async (CreateAssetRequest body, AssetRequestService svc, HttpContext ctx)
            => Results.Created("/api/asset-requests/mine", await svc.CreateAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequireAuthorization();
        g.MapPost("/{id:guid}/cancel", async (Guid id, AssetRequestService svc, HttpContext ctx) =>
        {
            await svc.CancelAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequireAuthorization();
        // deciding and fulfilling
        g.MapGet("/", async (string? status, int? page, int? pageSize, AssetRequestService svc, HttpContext ctx)
            => Results.Ok(await svc.ListAsync(status, page ?? 1, pageSize ?? 25, ctx.RequestAborted))).RequirePermission(Permissions.AssetRequestsApprove);
        g.MapGet("/pending-count", async (AssetRequestService svc, HttpContext ctx) => Results.Ok(new { count = await svc.PendingCountAsync(ctx.RequestAborted) })).RequirePermission(Permissions.AssetRequestsApprove);
        g.MapPost("/{id:guid}/approve", async (Guid id, DecideAssetRequest? body, AssetRequestService svc, HttpContext ctx) =>
        {
            await svc.DecideAsync(id, true, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetRequestsApprove);
        g.MapPost("/{id:guid}/reject", async (Guid id, DecideAssetRequest? body, AssetRequestService svc, HttpContext ctx) =>
        {
            await svc.DecideAsync(id, false, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetRequestsApprove);
        g.MapPost("/{id:guid}/fulfil", async (Guid id, FulfilAssetRequest body, AssetRequestService svc, HttpContext ctx) =>
        {
            await svc.FulfilAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent();
        }).RequirePermission(Permissions.AssetsAssign);
    }

    private static void MapMaster(IEndpointRouteBuilder app)
    {
        var c = app.MapGroup("/api/asset-categories");
        c.MapGet("/", async (bool? includeArchived, AssetMasterService svc, HttpContext ctx) => Results.Ok(await svc.CategoriesAsync(includeArchived ?? false, ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterRead);
        c.MapPost("/", async (SaveCategory body, AssetMasterService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateCategoryAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/asset-categories/{r.Id}", r);
        }).RequirePermission(Permissions.AssetMasterManage);
        c.MapPut("/{id:guid}", async (Guid id, SaveCategory body, AssetMasterService svc, HttpContext ctx)
            => Results.Ok(await svc.UpdateCategoryAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        c.MapPost("/{id:guid}/archive", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetCategoryArchivedAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        c.MapPost("/{id:guid}/restore", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetCategoryArchivedAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);

        var l = app.MapGroup("/api/locations");
        l.MapGet("/", async (bool? includeArchived, AssetMasterService svc, HttpContext ctx) => Results.Ok(await svc.LocationsAsync(includeArchived ?? false, ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterRead);
        l.MapPost("/", async (SaveLocation body, AssetMasterService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateLocationAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/locations/{r.Id}", r);
        }).RequirePermission(Permissions.AssetMasterManage);
        l.MapPut("/{id:guid}", async (Guid id, SaveLocation body, AssetMasterService svc, HttpContext ctx)
            => Results.Ok(await svc.UpdateLocationAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        l.MapPost("/{id:guid}/archive", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetLocationArchivedAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        l.MapPost("/{id:guid}/restore", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetLocationArchivedAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);

        var vn = app.MapGroup("/api/vendors");
        vn.MapGet("/", async (bool? includeArchived, AssetCatalogService svc, HttpContext ctx) => Results.Ok(await svc.VendorsAsync(includeArchived ?? false, ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterRead);
        vn.MapPost("/", async (SaveVendor body, AssetCatalogService svc, HttpContext ctx) => { var r = await svc.CreateVendorAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/vendors/{r.Id}", r); }).RequirePermission(Permissions.AssetMasterManage);
        vn.MapPut("/{id:guid}", async (Guid id, SaveVendor body, AssetCatalogService svc, HttpContext ctx) => Results.Ok(await svc.UpdateVendorAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        vn.MapPost("/{id:guid}/archive", async (Guid id, AssetCatalogService svc, HttpContext ctx) => { await svc.SetVendorArchivedAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        vn.MapPost("/{id:guid}/restore", async (Guid id, AssetCatalogService svc, HttpContext ctx) => { await svc.SetVendorArchivedAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);

        var md = app.MapGroup("/api/asset-models");
        md.MapGet("/", async (Guid? categoryId, bool? includeArchived, AssetCatalogService svc, HttpContext ctx) => Results.Ok(await svc.ModelsAsync(categoryId, includeArchived ?? false, ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterRead);
        md.MapPost("/", async (SaveModel body, AssetCatalogService svc, HttpContext ctx) => { var r = await svc.CreateModelAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/asset-models/{r.Id}", r); }).RequirePermission(Permissions.AssetMasterManage);
        md.MapPut("/{id:guid}", async (Guid id, SaveModel body, AssetCatalogService svc, HttpContext ctx) => Results.Ok(await svc.UpdateModelAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        md.MapPost("/{id:guid}/archive", async (Guid id, AssetCatalogService svc, HttpContext ctx) => { await svc.SetModelArchivedAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        md.MapPost("/{id:guid}/restore", async (Guid id, AssetCatalogService svc, HttpContext ctx) => { await svc.SetModelArchivedAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);

        var k = app.MapGroup("/api/cost-centers");
        k.MapGet("/", async (bool? includeArchived, AssetMasterService svc, HttpContext ctx) => Results.Ok(await svc.CostCentersAsync(includeArchived ?? false, ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterRead);
        k.MapPost("/", async (SaveCostCenter body, AssetMasterService svc, HttpContext ctx) =>
        {
            var r = await svc.CreateCostCenterAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Created($"/api/cost-centers/{r.Id}", r);
        }).RequirePermission(Permissions.AssetMasterManage);
        k.MapPut("/{id:guid}", async (Guid id, SaveCostCenter body, AssetMasterService svc, HttpContext ctx)
            => Results.Ok(await svc.UpdateCostCenterAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.AssetMasterManage);
        k.MapPost("/{id:guid}/archive", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetCostCenterArchivedAsync(id, true, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
        k.MapPost("/{id:guid}/restore", async (Guid id, AssetMasterService svc, HttpContext ctx) => { await svc.SetCostCenterArchivedAsync(id, false, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.AssetMasterManage);
    }
}
