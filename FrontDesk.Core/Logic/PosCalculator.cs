namespace FrontDesk.Core.Logic;

public sealed record PaymentSettlementResult(
    decimal GrandTotal,
    decimal TotalNonKreditPaid,
    decimal Kembalian,
    decimal TotalKredit,
    bool IsValid);

public sealed record TotalsBreakdownResult(
    decimal SubtotalItems,
    decimal DiskonFaktur,
    decimal Potongan,
    decimal DppNet,
    decimal PpnNominal,
    decimal BiayaLain,
    decimal AdminKartuNilai,
    decimal BiayaAdminKredit,
    decimal RoundingAdjustment,
    decimal GrandTotal);

public sealed record SetoranCalcResult(
    decimal TotalTunaiFisik,
    decimal TotalPengeluaran,
    decimal TotalUangSetoran,
    decimal ExpectedDrawer,
    decimal Selisih);

public static class PosCalculator
{
    public static TotalsBreakdownResult ComputeTotalsBreakdown(
        decimal subtotalItems,
        decimal diskonFakturPersen,
        decimal potongan,
        decimal ppnPersen,
        decimal biayaLain,
        decimal adminKartuNilai,
        decimal biayaAdminKredit,
        decimal pembulatan = 0m,
        string? modePembulatan = "KEATAS")
    {
        decimal diskonFaktur = diskonFakturPersen > 0m
            ? Math.Round(subtotalItems * (diskonFakturPersen / 100m), 2, MidpointRounding.AwayFromZero)
            : 0m;
        decimal dppNet = Math.Max(0m, subtotalItems - diskonFaktur - Math.Max(0m, potongan));
        decimal ppnNominal = ppnPersen > 0m
            ? Math.Round(dppNet * (ppnPersen / 100m), 2, MidpointRounding.AwayFromZero)
            : 0m;
        decimal beforeRound = Math.Max(0m, dppNet + ppnNominal + Math.Max(0m, biayaLain) + Math.Max(0m, adminKartuNilai) + Math.Max(0m, biayaAdminKredit));
        decimal grandTotal = beforeRound;
        if (pembulatan > 1m)
        {
            var mode = (modePembulatan ?? "KEATAS").Trim().ToUpperInvariant();
            grandTotal = mode switch
            {
                "KEATAS" => Math.Ceiling(beforeRound / pembulatan) * pembulatan,
                "KEBAWAH" => Math.Floor(beforeRound / pembulatan) * pembulatan,
                _ => Math.Round(beforeRound / pembulatan, 0, MidpointRounding.AwayFromZero) * pembulatan
            };
        }
        return new TotalsBreakdownResult(
            subtotalItems,
            diskonFaktur,
            Math.Max(0m, potongan),
            dppNet,
            ppnNominal,
            Math.Max(0m, biayaLain),
            Math.Max(0m, adminKartuNilai),
            Math.Max(0m, biayaAdminKredit),
            grandTotal - beforeRound,
            grandTotal);
    }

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
        decimal pembulatan = 0m,
        decimal ppnPersen = 0m,
        string? modePembulatan = "TERDEKAT") =>
        ComputeTotalsBreakdown(
            subtotalItems,
            diskonFakturPersen,
            potongan,
            ppnPersen,
            biayaLain,
            adminKartuNilai,
            biayaAdminKredit,
            pembulatan,
            modePembulatan).GrandTotal;

    public static IReadOnlyList<string> EvaluateBelowCostLines(
        IEnumerable<(string NamaBarang, decimal HargaBeli, decimal QtyDasar, decimal Subtotal)> lines,
        decimal diskonFakturPersen = 0m,
        decimal potongan = 0m,
        decimal nilaiVoucher = 0m)
    {
        var list = lines.ToList();
        decimal subtotalItems = list.Sum(x => Math.Max(0m, x.Subtotal));
        decimal diskonFaktur = diskonFakturPersen > 0m
            ? Math.Round(subtotalItems * (diskonFakturPersen / 100m), 2, MidpointRounding.AwayFromZero)
            : 0m;
        decimal keepRatio = subtotalItems > 0m
            ? Math.Max(0m, subtotalItems - diskonFaktur - Math.Max(0m, potongan) - Math.Max(0m, nilaiVoucher)) / subtotalItems
            : 1m;

        var violations = new List<string>();
        foreach (var l in list)
        {
            if (l.HargaBeli <= 0m || l.QtyDasar <= 0m) continue;
            decimal netTotal = Math.Max(0m, l.Subtotal * keepRatio);
            decimal unitNet = netTotal / l.QtyDasar;
            if (unitNet + 0.01m < l.HargaBeli)
                violations.Add($"{l.NamaBarang} (Neto Rp {unitNet:N0} < Modal Rp {l.HargaBeli:N0})");
        }
        return violations;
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
    /// Rumus Tunggal Setoran Kasir (sinkron dengan KasirApiService &amp; BackOffice):
    /// Target Laci (ExpectedDrawer) = Saldo Awal + Penjualan Tunai Sistem - Pengeluaran Kasir
    /// Uang Fisik Disetor (TotalUangSetoran) = Total Pecahan Fisik
    /// Selisih = Uang Fisik Disetor - Target Laci
    /// </summary>
    public static SetoranCalcResult ComputeSetoran(
        decimal saldoAwal,
        decimal expectedTunai,
        IEnumerable<decimal> tunaiSubtotals,
        IEnumerable<decimal> keluarSubtotals)
    {
        decimal fisik = tunaiSubtotals.Sum();
        decimal keluar = keluarSubtotals.Sum();
        decimal totalSetor = fisik;
        decimal expectedDrawer = saldoAwal + expectedTunai - keluar;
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

