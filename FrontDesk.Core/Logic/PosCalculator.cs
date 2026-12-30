namespace FrontDesk.Core.Logic;

public sealed record PaymentSettlementResult(
    decimal GrandTotal,
    decimal TotalNonKreditPaid,
    decimal Kembalian,
    decimal TotalKredit,
    bool IsValid);

public sealed record SetoranCalcResult(
    decimal TotalTunaiFisik,
    decimal TotalPengeluaran,
    decimal TotalUangSetoran,
    decimal ExpectedDrawer,
    decimal Selisih);

public static class PosCalculator
{
    /// <summary>
    /// Identik dengan perhitungan Grand Total di FrmBayarPenjualan / PosService.
    /// </summary>
    public static decimal ComputeGrandTotal(
        decimal subtotalItems,
        decimal diskonFakturPersen,
        decimal potongan,
        decimal biayaLain,
        decimal adminKartuNilai,
        decimal biayaAdminKredit,
        decimal pembulatan = 0m)
    {
        decimal diskonFaktur = diskonFakturPersen > 0m
            ? Math.Round(subtotalItems * (diskonFakturPersen / 100m), 2, MidpointRounding.AwayFromZero)
            : 0m;
        decimal raw = Math.Max(0m, subtotalItems - diskonFaktur - potongan + biayaLain + adminKartuNilai + biayaAdminKredit);
        if (pembulatan > 1m)
            raw = Math.Round(raw / pembulatan, 0, MidpointRounding.AwayFromZero) * pembulatan;
        return raw;
    }

    /// <summary>
    /// Identik dengan FrmBayarPenjualan_tBayar_Change (0x00a11010):
    /// - Mode Tunai: Kembalian = TotalBayar - GrandTotal (valid jika >= 0).
    /// - Mode Kredit: TotalKredit = Max(0, GrandTotal - Tunai - Voucher - Kartu - Poin).
    /// </summary>
    public static PaymentSettlementResult ComputeSettlement(
        decimal grandTotal,
        bool isKredit,
        decimal tunai,
        decimal voucher,
        decimal kartu,
        decimal poin)
    {
        decimal paid = Math.Max(0m, tunai) + Math.Max(0m, voucher) + Math.Max(0m, kartu) + Math.Max(0m, poin);
        if (isKredit)
        {
            decimal sisaKredit = Math.Max(0m, grandTotal - paid);
            decimal kembali = Math.Max(0m, paid - grandTotal);
            return new PaymentSettlementResult(grandTotal, paid, kembali, sisaKredit, true);
        }

        decimal kembalian = paid - grandTotal;
        return new PaymentSettlementResult(grandTotal, paid, Math.Max(0m, kembalian), 0m, kembalian >= 0m);
    }

    /// <summary>
    /// Mem-parse formula qty cepat kasir secara stateless:
    /// - "5*899123" -> (5, "899123")
    /// - "2.5*BRG01" -> (2.5, "BRG01")
    /// - "*5 899123" -> (5, "899123")
    /// - "*5" berdiri sendiri tidak lagi menyimpan state -> (null, "*5")
    /// </summary>
    public static (decimal? QtyOverride, string Code) ParseBarcodeInput(string raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(s))
            return (null, string.Empty);

        // 1. Format alternatif "*n barcode" (harus ada kode barang setelah spasi)
        if (s.StartsWith('*'))
        {
            var body = s[1..].Trim();
            var parts = body.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                decimal.TryParse(parts[0].Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out decimal qPrefix) &&
                qPrefix > 0m)
            {
                return (qPrefix, parts[1].Trim());
            }
            return (null, s);
        }

        // 2. Format utama stateless "n*barcode" (contoh: "5*899123")
        int starIdx = s.IndexOf('*');
        if (starIdx > 0 && starIdx < s.Length - 1)
        {
            var qtyPart = s[..starIdx].Trim();
            var codePart = s[(starIdx + 1)..].Trim();
            if (!string.IsNullOrEmpty(codePart) &&
                decimal.TryParse(qtyPart.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out decimal q) &&
                q > 0m)
            {
                return (q, codePart);
            }
        }

        return (null, s);
    }

    /// <summary>
    /// Identik dengan FrmZSetoranKasir: membandingkan uang fisik + pengeluaran kasir terhadap modal awal + penjualan tunai bersih.
    /// </summary>
    public static SetoranCalcResult ComputeSetoran(
        decimal saldoAwal,
        decimal expectedTunai,
        IEnumerable<decimal> tunaiSubtotals,
        IEnumerable<decimal> keluarSubtotals)
    {
        decimal fisik = tunaiSubtotals.Sum();
        decimal keluar = keluarSubtotals.Sum();
        decimal totalSetor = fisik + keluar;
        decimal expectedDrawer = saldoAwal + expectedTunai;
        decimal selisih = totalSetor - expectedDrawer;
        return new SetoranCalcResult(fisik, keluar, totalSetor, expectedDrawer, selisih);
    }

    /// <summary>
    /// Menghasilkan daftar nominal Pecahan Cepat realistis untuk mata uang Rupiah.
    /// Contoh:
    /// - 17.500 -> [17.500, 18.000, 20.000, 50.000, 100.000]
    /// - 25.000 -> [25.000, 30.000, 50.000, 100.000]
    /// - 105.000 -> [105.000, 110.000, 120.000, 150.000, 200.000]
    /// </summary>
    public static IReadOnlyList<decimal> ComputeSmartCashAmounts(decimal grandTotal)
    {
        if (grandTotal <= 0m)
            return [10000m, 20000m, 50000m, 100000m];

        var candidates = new SortedSet<decimal> { grandTotal };
        var steps = new List<decimal>();

        // Sertakan pembulatan Rp 1.000 hanya jika nominal tidak bulat ribuan (mis. 17.500 -> 18.000)
        if (grandTotal % 1000m != 0m)
            steps.Add(1000m);

        steps.Add(5000m);
        steps.Add(10000m);
        if (grandTotal >= 50000m)
            steps.Add(20000m);
        steps.Add(50000m);
        steps.Add(100000m);
        if (grandTotal >= 100000m)
            steps.Add(200000m);

        foreach (var s in steps)
        {
            decimal next = Math.Ceiling(grandTotal / s) * s;
            if (next <= grandTotal) next += s;
            candidates.Add(next);
        }

        // Jika hasil masih terlalu sedikit untuk nominal besar, tambahkan kelipatan 500rb
        if (candidates.Count < 4)
        {
            decimal next500k = Math.Ceiling(grandTotal / 500000m) * 500000m;
            if (next500k <= grandTotal) next500k += 500000m;
            candidates.Add(next500k);
        }

        return candidates.Take(5).ToList();
    }
}

