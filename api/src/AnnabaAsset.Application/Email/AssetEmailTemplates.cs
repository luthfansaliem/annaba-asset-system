using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Assets;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Email;

/// <summary>Asset emails (PRD CUS-006, NTF-001). Short, escaped, bilingual like the rest, and they never carry costs.</summary>
public static partial class EmailTemplates
{
    public static EmailMessage AssetHandedOut(string to, string name, string tag, string asset, DateOnly? due, string link) =>
        Bi(to, name, link,
            new($"{Clip(asset, 80)} was handed to you", $"{tag} · {Clip(asset, 120)} is now with you.{(due is null ? "" : $" Please return it by {due:yyyy-MM-dd}.")}", "See my assets", "If this is a mistake, tell the person who gave it to you."),
            new($"{Clip(asset, 80)} diserahkan kepada Anda", $"{tag} · {Clip(asset, 120)} sekarang ada pada Anda.{(due is null ? "" : $" Mohon kembalikan sebelum {due:yyyy-MM-dd}.")}", "Lihat aset saya", "Jika ini keliru, beri tahu orang yang menyerahkannya."));

    public static EmailMessage StocktakeStarted(string to, string name, string stocktake, int items, string link) =>
        Bi(to, name, link,
            new("A stocktake has started", $"{Clip(stocktake, 120)} was started by its schedule. {items} asset(s) are waiting to be counted.", "Open the stocktake", "You receive this because you manage stocktakes."),
            new("Stock opname dimulai", $"{Clip(stocktake, 120)} dimulai oleh jadwalnya. {items} aset menunggu untuk dihitung.", "Buka stock opname", "Anda menerima ini karena Anda mengelola stock opname."));

    public static EmailMessage AssetRequestSubmitted(string to, string name, string requester, string what, string reason, string link) =>
        Bi(to, name, link,
            new("An asset request is waiting for your decision", $"{requester} sent a request: {Clip(what, 120)}. Reason: {Clip(reason, 300)}", "Review the request", "You receive this because you can decide asset requests. Requests from you are decided by someone else."),
            new("Permintaan aset menunggu keputusan Anda", $"{requester} mengirim permintaan: {Clip(what, 120)}. Alasan: {Clip(reason, 300)}", "Tinjau permintaan", "Anda menerima ini karena Anda dapat memutuskan permintaan aset. Permintaan dari Anda diputuskan oleh orang lain."));

    public static EmailMessage AssetRequestDecided(string to, string name, bool approved, string what, string? note, string link) =>
        Bi(to, name, link,
            new(approved ? "Your asset request was approved" : "Your asset request was rejected", $"Your request ({Clip(what, 120)}) was {(approved ? "approved" : "rejected")}.{(string.IsNullOrWhiteSpace(note) ? "" : $" Note: {Clip(note, 300)}")}", "See your requests", "If you have questions, ask the person who decided."),
            new(approved ? "Permintaan aset Anda disetujui" : "Permintaan aset Anda ditolak", $"Permintaan Anda ({Clip(what, 120)}) {(approved ? "disetujui" : "ditolak")}.{(string.IsNullOrWhiteSpace(note) ? "" : $" Catatan: {Clip(note, 300)}")}", "Lihat permintaan Anda", "Jika ada pertanyaan, tanyakan kepada orang yang memutuskan."));

    public static EmailMessage WorkOrderAssigned(string to, string name, string number, string title, string asset, DateOnly? due, string link) =>
        Bi(to, name, link,
            new($"Work order {number} was assigned to you", $"{Clip(title, 120)} on {Clip(asset, 120)}.{(due is null ? "" : $" Due {due:yyyy-MM-dd}.")}", "Open the work order", "You receive this because the work was assigned to you."),
            new($"Perintah kerja {number} ditugaskan kepada Anda", $"{Clip(title, 120)} pada {Clip(asset, 120)}.{(due is null ? "" : $" Jatuh tempo {due:yyyy-MM-dd}.")}", "Buka perintah kerja", "Anda menerima ini karena pekerjaan ditugaskan kepada Anda."));

    public static EmailMessage DisposalRequested(string to, string name, string asset, string kind, string link) =>
        Bi(to, name, link,
            new("A disposal is waiting for your decision", $"A request to dispose of {Clip(asset, 120)} ({kind}) is waiting.", "Review the disposal", "You receive this because you can approve disposals. Requests from you are decided by someone else."),
            new("Pelepasan aset menunggu keputusan Anda", $"Permintaan pelepasan {Clip(asset, 120)} ({kind}) sedang menunggu.", "Tinjau pelepasan", "Anda menerima ini karena Anda dapat menyetujui pelepasan. Permintaan dari Anda diputuskan oleh orang lain."));

    private static string KindEn(RenewalKind k, string? title) => title ?? k switch
    {
        RenewalKind.Registration => "Vehicle registration (STNK)", RenewalKind.RoadTax => "Annual vehicle tax", RenewalKind.Inspection => "Roadworthiness test (KIR)",
        RenewalKind.Insurance => "Insurance", RenewalKind.Permit => "Permit", _ => "Document",
    };
    private static string KindId(RenewalKind k, string? title) => title ?? k switch
    {
        RenewalKind.Registration => "STNK", RenewalKind.RoadTax => "Pajak kendaraan tahunan", RenewalKind.Inspection => "Uji KIR",
        RenewalKind.Insurance => "Asuransi", RenewalKind.Permit => "Izin", _ => "Dokumen",
    };
    private static string WhenEn(DateOnly d, DateOnly today) { var n = d.DayNumber - today.DayNumber; return n < 0 ? $"expired {d:yyyy-MM-dd}" : n == 0 ? "expires today" : $"expires {d:yyyy-MM-dd} ({n} day(s))"; }
    private static string WhenId(DateOnly d, DateOnly today) { var n = d.DayNumber - today.DayNumber; return n < 0 ? $"habis {d:yyyy-MM-dd}" : n == 0 ? "habis hari ini" : $"habis {d:yyyy-MM-dd} ({n} hari lagi)"; }

    /// <summary>The list for the people who manage assets. At most 25 lines; the rest are counted.</summary>
    public static EmailMessage RenewalsDue(string to, string name, IReadOnlyList<RenewalReminder> items, DateOnly today, string link)
    {
        const int max = 25;
        string Lines(Func<RenewalReminder, string> one, string moreFmt) => string.Join("; ", items.Take(max).Select(one)) + (items.Count > max ? string.Format(moreFmt, items.Count - max) : "");
        var en = Lines(i => $"{i.Tag} {Clip(i.Asset, 60)}: {KindEn(i.Kind, i.Title)}{(i.Number is null ? "" : $" {i.Number}")} {WhenEn(i.ExpiresOn, today)}", "; and {0} more");
        var id = Lines(i => $"{i.Tag} {Clip(i.Asset, 60)}: {KindId(i.Kind, i.Title)}{(i.Number is null ? "" : $" {i.Number}")} {WhenId(i.ExpiresOn, today)}", "; dan {0} lainnya");
        return Bi(to, name, link,
            new($"{items.Count} document(s) to renew", $"These documents expire soon or have expired: {en}.", "See documents to renew", "You receive this because you manage assets. Each end date is reminded once."),
            new($"{items.Count} dokumen perlu diperpanjang", $"Dokumen berikut akan atau sudah habis masa berlakunya: {id}.", "Lihat dokumen yang perlu diperpanjang", "Anda menerima ini karena Anda mengelola aset. Setiap tanggal berakhir diingatkan satu kali."));
    }

    public static EmailMessage RenewalDueForHolder(string to, string name, RenewalReminder i, DateOnly today, string link) =>
        Bi(to, name, link,
            new($"{KindEn(i.Kind, i.Title)} for {Clip(i.Asset, 60)} needs renewing", $"{i.Tag} · {Clip(i.Asset, 120)}: {KindEn(i.Kind, i.Title)}{(i.Number is null ? "" : $" {i.Number}")} {WhenEn(i.ExpiresOn, today)}.", "See my assets", "You receive this because the asset is with you. The people who manage assets have been told as well."),
            new($"{KindId(i.Kind, i.Title)} {Clip(i.Asset, 60)} perlu diperpanjang", $"{i.Tag} · {Clip(i.Asset, 120)}: {KindId(i.Kind, i.Title)}{(i.Number is null ? "" : $" {i.Number}")} {WhenId(i.ExpiresOn, today)}.", "Lihat aset saya", "Anda menerima ini karena aset ini ada pada Anda. Pengelola aset juga sudah diberi tahu."));

    public static EmailMessage LowStock(string to, string name, string code, string item, decimal onHand, decimal min, string unit, string link) =>
        Bi(to, name, link,
            new($"Low stock: {Clip(item, 80)}", $"{code} · {Clip(item, 120)} is down to {onHand:0.##} {unit}, below the reorder level of {min:0.##} {unit}.", "Open the item", "You receive this because you hand out stock. You'll be told again only after it has been restocked and falls low again."),
            new($"Stok menipis: {Clip(item, 80)}", $"{code} · {Clip(item, 120)} tinggal {onHand:0.##} {unit}, di bawah batas minimum {min:0.##} {unit}.", "Buka barang", "Anda menerima ini karena Anda mengeluarkan stok. Anda baru diberi tahu lagi setelah stok diisi ulang lalu menipis kembali."));
}
