using AnnabaAsset.Application.Abstractions;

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
}
