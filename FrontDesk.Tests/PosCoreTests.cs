using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;
using FrontDesk.Infrastructure.Config;
using Xunit;

namespace FrontDesk.Tests;

public sealed class PosCoreTests
{
    [Theory]
    [InlineData("*5 899123", 5.0, "899123")]
    [InlineData("*12", null, "*12")]
    [InlineData("5*899123", 5.0, "899123")]
    [InlineData("8991234567890", null, "8991234567890")]
    public void ParseBarcodeInput_HandlesQtyPrefix(string raw, double? expectedQty, string expectedCode)
    {
        var (qty, code) = PosCalculator.ParseBarcodeInput(raw);
        Assert.Equal(expectedQty.HasValue ? (decimal)expectedQty.Value : null, qty);
        Assert.Equal(expectedCode, code);
    }

    [Fact]
    public void ComputeGrandTotal_AppliesDiscountFeesAndRounding()
    {
        var total = PosCalculator.ComputeGrandTotal(100000m, 10m, 500m, 1200m, 0m, 0m, 500m);
        Assert.Equal(90500m, total);
    }

    [Fact]
    public void ComputeSettlement_CreditWithDownPayment_SubtractsAllNonCreditPayments()
    {
        var res = PosCalculator.ComputeSettlement(250000m, isKredit: true, tunai: 50000m, voucher: 25000m, kartu: 25000m, poin: 10000m);
        Assert.True(res.IsValid);
        Assert.Equal(140000m, res.TotalKredit);
        Assert.Equal(0m, res.Kembalian);
    }

    [Fact]
    public void ComputeSettlement_Cash_ValidatesSufficientPayment()
    {
        var shortPay = PosCalculator.ComputeSettlement(50000m, false, 40000m, 0m, 0m, 0m);
        Assert.False(shortPay.IsValid);

        var okPay = PosCalculator.ComputeSettlement(50000m, false, 100000m, 0m, 0m, 0m);
        Assert.True(okPay.IsValid);
        Assert.Equal(50000m, okPay.Kembalian);
    }

    [Fact]
    public void ComputeSetoran_IncludesCashDrawerAndExpenses()
    {
        var calc = PosCalculator.ComputeSetoran(200000m, 800000m, [500000m, 450000m], [50000m]);
        Assert.Equal(950000m, calc.TotalTunaiFisik);
        Assert.Equal(50000m, calc.TotalPengeluaran);
        Assert.Equal(950000m, calc.TotalUangSetoran);
        Assert.Equal(950000m, calc.ExpectedDrawer);
        Assert.Equal(0m, calc.Selisih);
    }

    [Fact]
    public void ReceiptFormatter_Formats40And32ColumnsWithPromoVoucher()
    {
        var data = new ReceiptData
        {
            StoreName = "TOKO MARIS",
            Notrans = "TS261226000001",
            Tanggal = "2026-12-26",
            Kasir = "Budi",
            Member = "Andi",
            Items = [new ReceiptLineItem("Kopi Susu 250ml", 2, "PCS", 8000m, 1000m, 15000m)],
            Subtotal = 15000m,
            GrandTotal = 15000m,
            Dibayar = 20000m,
            Kembalian = 5000m,
            TotalHemat = 1000m,
            PoinDidapat = 5,
            TotalPoinMember = 125,
            PromoVoucherKode = "VCR26122600001",
            PromoVoucherNilai = 10000m,
            PromoVoucherAkhir = "2027-01-25"
        };

        var r40 = ReceiptFormatter.FormatSalesReceiptText(data, 40);
        Assert.Contains("TOKO MARIS", r40);
        Assert.Contains("ANDA HEMAT", r40);
        Assert.Contains("VOUCHER DISKON", r40);
        Assert.Contains("VCR26122600001", r40);

        var r32 = ReceiptFormatter.FormatSalesReceiptText(data, 32);
        Assert.Contains("--------------------------------", r32);

        var esc = ReceiptFormatter.BuildEscPosBytes(r40, cutPaper: true, cashDrawerPulse: [27, 112, 0, 64, 240]);
        Assert.Equal(0x1B, esc[0]);
        Assert.Equal(0x40, esc[1]);
        Assert.Equal(27, esc[2]);
    }

    [Fact]
    public void ParseByteCsv_ParsesCashDrawerCode()
    {
        var bytes = TerminalSettingIniReader.ParseByteCsv("27,112,0,64,240");
        Assert.Equal(new byte[] { 27, 112, 0, 64, 240 }, bytes);
    }

    [Fact]
    public void FormatOperationalReceipts_ContainExpectedHeaders()
    {
        var ret = ReceiptFormatter.FormatReturnReceiptText("TOKO MARIS", "TR001", "TS001", "Tukar Uang", "Budi", [("Kopi", 2m, 8000m)], 16000m, "Rusak", 32);
        Assert.Contains("BUKTI RETUR PENJUALAN", ret);
        Assert.Contains("TR001", ret);

        var inst = ReceiptFormatter.FormatInstallmentReceiptText("TOKO MARIS", "Andi", "Tunai", "REF1", [("TS009", 1, 50000m, 0m, 2000m)], 40);
        Assert.Contains("BUKTI PEMBAYARAN CICILAN", inst);
        Assert.Contains("52.000", inst);

        var svc = ReceiptFormatter.FormatServiceReceiptText("TOKO MARIS", "TANDA TERIMA SERVICE", "SV001", "Budi", "Ganti Baterai", 150000m, 50000m, "Proses", "Test", 40);
        Assert.Contains("TANDA TERIMA SERVICE", svc);
        Assert.Contains("100.000", svc);

        var pnd = ReceiptFormatter.FormatPendingOrderText("TOKO MARIS", "PND01", "Umum", [("Gula", 2m, "PCS", 15000m)], 40);
        Assert.Contains("ORDER PENDING", pnd);
        Assert.Contains("30.000", pnd);

        var pts = ReceiptFormatter.FormatPointRedeemReceiptText("TOKO MARIS", "TP01", "Andi", 10, null, [("Mug", 1m, 10)], 40);
        Assert.Contains("BUKTI PENUKARAN POIN", pts);

        var gft = ReceiptFormatter.FormatGiftReceiptText("TOKO MARIS", "HD01", "Andi", "Ultah", [("Payung", 1m)], 40);
        Assert.Contains("BUKTI PEMBERIAN HADIAH", gft);

        var kas = ReceiptFormatter.FormatPettyCashReceiptText("TOKO MARIS", "PC01", "Kantor", "Keluar", 25000m, "Plastik", "INV1", 40);
        Assert.Contains("BUKTI KAS KECIL", kas);

        var pk = ReceiptFormatter.FormatInternalUsageText("TOKO MARIS", "PK01", "Operasional", [("B1", "Sabun", 2m)], 40);
        Assert.Contains("BUKTI PEMAKAIAN INTERNAL", pk);
    }

    [Fact]
    public void ComputeSmartCashAmounts_GeneratesExactAndNextRoundedDenominations()
    {
        // Contoh 1: 17.500 -> 17.500, 18.000, 20.000, 50.000, 100.000
        var list17k5 = PosCalculator.ComputeSmartCashAmounts(17500m);
        Assert.Equal(new decimal[] { 17500m, 18000m, 20000m, 50000m, 100000m }, list17k5);

        // Contoh 2: 25.000 -> 25.000, 30.000, 50.000, 100.000
        var list25k = PosCalculator.ComputeSmartCashAmounts(25000m);
        Assert.Equal(new decimal[] { 25000m, 30000m, 50000m, 100000m }, list25k);

        // Contoh 3: 105.000 -> 105.000, 110.000, 120.000, 150.000, 200.000
        var list105k = PosCalculator.ComputeSmartCashAmounts(105000m);
        Assert.Equal(new decimal[] { 105000m, 110000m, 120000m, 150000m, 200000m }, list105k);

        // Contoh 4: 42.500 -> 42.500, 43.000, 45.000, 50.000, 100.000
        var list42k5 = PosCalculator.ComputeSmartCashAmounts(42500m);
        Assert.Equal(new decimal[] { 42500m, 43000m, 45000m, 50000m, 100000m }, list42k5);
    }

    [Fact]
    public void FormatPendingOrderText_AlignsColumnsLikeSalesReceipt()
    {
        var txt40 = ReceiptFormatter.FormatPendingOrderText(
            "TOKO MARIS",
            "TP12202600001",
            "Andi",
            [("Kopi Susu 250ml", 2m, "PCS", 10000m, 2000m)],
            columns: 40,
            storeAddress: "Jl. Raya No. 1",
            storePhone: "08123456789",
            caraBayar: "Tunai");

        Assert.Contains("TOKO MARIS", txt40);
        Assert.Contains("ORDER PENDING (BELUM BAYAR)", txt40);
        Assert.Contains("No.Pending: TP12202600001", txt40);
        Assert.Contains("Cara Bayar: Tunai", txt40);
        Assert.Contains("Potongan", txt40);
        Assert.Contains("EST. TOTAL", txt40);
        Assert.Contains("18.000", txt40);
    }

    [Fact]
    public void ParseBarcodeInput_SupportsNStarBarcode_AndRejectsStatefulQtyOnly()
    {
        Assert.Equal((5m, "899123456"), PosCalculator.ParseBarcodeInput("5*899123456"));
        Assert.Equal((2.5m, "BRG01"), PosCalculator.ParseBarcodeInput("2.5*BRG01"));
        Assert.Equal((5m, "899123456"), PosCalculator.ParseBarcodeInput("*5 899123456"));
        Assert.Equal((null, "*5"), PosCalculator.ParseBarcodeInput("*5"));
        Assert.Equal((null, "899123456"), PosCalculator.ParseBarcodeInput("899123456"));
        Assert.Equal((null, "ABC*123"), PosCalculator.ParseBarcodeInput("ABC*123"));
    }

    [Fact]
    public void ComputeTotalsBreakdown_AppliesPpnAndAllRoundingModes()
    {
        // Subtotal 100.000 - Diskon 10% (10.000) = DPP 90.000; + PPN 11% (9.900) = 99.900; + BiayaLain 140 = 100.040
        var keAtas = PosCalculator.ComputeTotalsBreakdown(100000m, 10m, 0m, 11m, 140m, 0m, 0m, 100m, "KEATAS");
        Assert.Equal(90000m, keAtas.DppNet);
        Assert.Equal(9900m, keAtas.PpnNominal);
        Assert.Equal(100100m, keAtas.GrandTotal);
        Assert.Equal(60m, keAtas.RoundingAdjustment);

        var keBawah = PosCalculator.ComputeTotalsBreakdown(100000m, 10m, 0m, 11m, 140m, 0m, 0m, 100m, "KEBAWAH");
        Assert.Equal(100000m, keBawah.GrandTotal);

        var terdekat = PosCalculator.ComputeTotalsBreakdown(100000m, 10m, 0m, 11m, 140m, 0m, 0m, 100m, "TERDEKAT");
        Assert.Equal(100000m, terdekat.GrandTotal);
    }

    [Fact]
    public void EvaluateBelowCostLines_DetectsItemAndInvoiceDiscountErosion()
    {
        // Modal 9.500, harga jual 10.000 -> tanpa diskon faktur aman
        var okLines = PosCalculator.EvaluateBelowCostLines([("Gula", 9500m, 2m, 20000m)], 0m, 0m, 0m);
        Assert.Empty(okLines);

        // Diskon faktur 10% -> neto 18.000 / 2 = 9.000 < modal 9.500 -> terdeteksi
        var badLines = PosCalculator.EvaluateBelowCostLines([("Gula", 9500m, 2m, 20000m)], 10m, 0m, 0m);
        Assert.Single(badLines);
        Assert.Contains("Gula", badLines[0]);
    }
}
