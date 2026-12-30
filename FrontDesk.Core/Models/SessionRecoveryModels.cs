namespace FrontDesk.Core.Models;

public sealed class CartDraftItem
{
    public string KodeBarang { get; set; } = string.Empty;
    public string NamaBarang { get; set; } = string.Empty;
    public string SatuanDasar { get; set; } = "PCS";
    public string SatuanJual { get; set; } = "PCS";
    public decimal JmlKonversi { get; set; } = 1m;
    public decimal Qty { get; set; } = 1m;
    public decimal HargaBeli { get; set; }
    public decimal HargaSatuan { get; set; }
    public decimal DiskonPersen { get; set; }
    public decimal DiskonNominal { get; set; }
    public decimal? HargaOverride { get; set; }
    public bool HasManualDiscount { get; set; }
}

public sealed class CartDraftSnapshot
{
    public string UsrId { get; set; } = string.Empty;
    public string KodePelanggan { get; set; } = "Tunai";
    public string NamaPelanggan { get; set; } = "Tunai";
    public string? ActivePendingNotrans { get; set; }
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.Now;
    public List<CartDraftItem> Items { get; set; } = [];
}

public sealed class SessionRunMarker
{
    public bool IsRunning { get; set; }
    public string? UsrId { get; set; }
    public string? ActiveShiftNotrans { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

