using System.Net;
using System.Text;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;
using FrontDesk.Core.ViewModels.Dialogs;
using FrontDesk.Infrastructure.Api;
using FrontDesk.Infrastructure.Config;
using FrontDesk.Infrastructure.State;
using Xunit;

namespace FrontDesk.Tests;

public sealed class DialogAndInfrastructureTests
{
    [Fact]
    public void TerminalSettingIniReader_GetUserConfigPath_UsesLocalAppData()
    {
        var userPath = TerminalSettingIniReader.GetUserConfigPath();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(localAppData, userPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SimposFrontDesk", userPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Setting.ini", userPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TerminalSettingIniReader_SaveAndLoad_RoundTripsAllFieldsAtomically()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SimposFrontDeskTests_" + Guid.NewGuid().ToString("N"));
        var iniPath = Path.Combine(tempDir, "Nested", "Setting.ini");
        try
        {
            var original = new TerminalSettings
            {
                LastUser = "kasir02",
                ApiBaseUrl = "http://192.168.1.10:5050",
                PrinterName = "EPSON TM-T82",
                ReceiptColumns = 32,
                CashierPrinterUSB = false,
                PrinterConfirm = false,
                AlertRetur = true,
                HargaLbhRendah = false,
                DualScreenEnabled = true,
                TouchMode = true,
                DisplayScale = PosDisplayScale.EkstraBesar,
                PortCashDrawer = "COM3",
                CashDrawerCode = [27, 112, 0, 50, 250]
            };

            TerminalSettingIniReader.SaveLocal(original, iniPath);
            Assert.True(File.Exists(iniPath));

            var loaded = TerminalSettingIniReader.Load(iniPath);
            Assert.Equal("kasir02", loaded.LastUser);
            Assert.Equal("http://192.168.1.10:5050", loaded.ApiBaseUrl);
            Assert.Equal("EPSON TM-T82", loaded.PrinterName);
            Assert.Equal(32, loaded.ReceiptColumns);
            Assert.False(loaded.CashierPrinterUSB);
            Assert.False(loaded.PrinterConfirm);
            Assert.True(loaded.AlertRetur);
            Assert.False(loaded.HargaLbhRendah);
            Assert.True(loaded.DualScreenEnabled);
            Assert.True(loaded.TouchMode);
            Assert.Equal(PosDisplayScale.EkstraBesar, loaded.DisplayScale);
            Assert.Equal("COM3", loaded.PortCashDrawer);
            Assert.Equal(new byte[] { 27, 112, 0, 50, 250 }, loaded.CashDrawerCode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ReceiptFormatter_BuildEscPosBytes_TransliteratesUnicodeWithoutQuestionMarks()
    {
        var text = "Kopi Susu × 2 — Paket • “Spesial” Café";
        var bytes = ReceiptFormatter.BuildEscPosBytes(text, cutPaper: false);
        var asciiPayload = Encoding.ASCII.GetString(bytes, 2, bytes.Length - 5);

        Assert.DoesNotContain("?", asciiPayload);
        Assert.Contains("Kopi Susu x 2 - Paket * \"Spesial\" Cafe", asciiPayload);
    }

    [Fact]
    public async Task KasirApiClient_AttachesBearerPerRequest_AndHonorsCancellationToken()
    {
        string? capturedAuth = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            await Task.Delay(5, ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true,"data":true}""", Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        using var client = new KasirApiClient("http://localhost:5050", http);
        client.SetBearerToken("jwt-token-123");

        var okRes = await client.CheckHealthAsync();
        Assert.True(okRes.Success);
        Assert.Equal("Bearer jwt-token-123", capturedAuth);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelledRes = await client.CheckHealthAsync(cts.Token);
        Assert.False(cancelledRes.Success);
        Assert.Contains("dibatalkan", cancelledRes.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PaymentDialogViewModel_LiveTunaiUpdatesKembalian_AndCardTypesMatchDb()
    {
        var api = new FakeKasirApiClient();
        var session = new SessionState();
        var cust = new CustomerStatusModel();
        var items = new List<CartItemModel> { new() { KodeBarang = "B1", NamaBarang = "Teh", Qty = 1m, HargaSatuan = 25000m, Subtotal = 25000m } };

        using var vm = new PaymentDialogViewModel(api, session, "SIMPOS", "Kasir", cust, items, 25000m, 25000m, null, null, [new BankOption("BCA", "BCA", 2m), new BankOption("QRIS", "QRIS", 2m)]);

        // Jenis kartu hanya Debet & Kartu Kredit (QRIS ada di pilihan Bank)
        Assert.Equal(new[] { "Debet", "Kartu Kredit" }, vm.JenisKartuOptions);
        Assert.Contains(vm.Banks, b => b.KodeBank == "QRIS");

        // Pecahan cepat 25.000 -> Uang Pas, 30.000, 50.000, 100.000
        Assert.Equal(new decimal[] { 25000m, 30000m, 50000m, 100000m }, vm.SmartCashOptions.Select(x => x.Amount).ToArray());

        // Simulasi ketikan live: 20000 -> kurang bayar 5.000; 50000 -> kembalian 25.000
        vm.UpdateLiveTunai(20000m);
        Assert.Equal("KURANG BAYAR", vm.SettlementLabelText);
        Assert.Equal("Rp 5.000", vm.SettlementValueText);
        Assert.Equal(-1, vm.SettlementState);

        vm.UpdateLiveTunai(50000m);
        Assert.Equal("KEMBALIAN TUNAI", vm.SettlementLabelText);
        Assert.Equal("Rp 25.000", vm.SettlementValueText);
        Assert.Equal(0, vm.SettlementState);
    }

    [Fact]
    public void LocalSessionRecoveryService_PersistsDraftsAndDetectsAbruptExit()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"simpos_rec_test_{Guid.NewGuid():N}");
        try
        {
            var svc = new LocalSessionRecoveryService(tempDir);

            // Awal belum pernah jalan -> bukan abrupt exit
            Assert.False(svc.WasLastSessionAbrupt("kasir1", out _));
            Assert.Null(svc.LoadCartDraft("kasir1"));

            // Sesi dimulai + simpan draft
            svc.MarkSessionStarted("kasir1", "SK26122700001");
            svc.SaveCartDraft(new CartDraftSnapshot
            {
                UsrId = "kasir1",
                KodePelanggan = "M001",
                NamaPelanggan = "Budi",
                ActivePendingNotrans = "TP12202600001",
                Items =
                [
                    new CartDraftItem
                    {
                        KodeBarang = "BRG01",
                        NamaBarang = "Kopi Susu",
                        SatuanJual = "PCS",
                        Qty = 3m,
                        HargaSatuan = 12000m,
                        DiskonNominal = 1000m
                    }
                ]
            });

            // Simulasi crash: proses baru membaca penanda & draft
            var afterCrash = new LocalSessionRecoveryService(tempDir);
            Assert.True(afterCrash.WasLastSessionAbrupt("kasir1", out var marker));
            Assert.Equal("SK26122700001", marker?.ActiveShiftNotrans);
            Assert.False(afterCrash.WasLastSessionAbrupt("kasir2", out _));

            var loaded = afterCrash.LoadCartDraft("kasir1");
            Assert.NotNull(loaded);
            Assert.Equal("M001", loaded!.KodePelanggan);
            Assert.Equal("TP12202600001", loaded.ActivePendingNotrans);
            Assert.Single(loaded.Items);
            Assert.Equal(3m, loaded.Items[0].Qty);
            Assert.Null(afterCrash.LoadCartDraft("kasir2"));

            // Clean exit & clear draft
            afterCrash.ClearCartDraft("kasir1");
            afterCrash.MarkSessionCleanExit();
            Assert.Null(afterCrash.LoadCartDraft("kasir1"));
            Assert.False(afterCrash.WasLastSessionAbrupt("kasir1", out _));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task QuickMemberDialogViewModel_ValidatesRequiredFields_WithInlineAndInfoBarErrors()
    {
        var api = new FakeKasirApiClient();
        using var vm = new QuickMemberDialogViewModel(api)
        {
            KodePelanggan = "",
            NamaPelanggan = ""
        };

        bool ok = await vm.SubmitAsync();
        Assert.False(ok);
        Assert.True(vm.HasError);
        Assert.NotEmpty(vm.KodeError);
        Assert.NotEmpty(vm.NamaError);

        vm.KodePelanggan = "M0099";
        vm.NamaPelanggan = "Siti Aminah";
        bool okValid = await vm.SubmitAsync();
        Assert.True(okValid);
        Assert.Equal("M0099", vm.SavedCustomerCode);
    }

    [Fact]
    public async Task TerminalSettingsDialogViewModel_ValidatesUrlAndDrawerBytes()
    {
        var api = new FakeKasirApiClient();
        var hw = new FakeHardwareBridge();
        var settings = new TerminalSettings();
        using var vm = new TerminalSettingsDialogViewModel(api, hw, settings)
        {
            ApiBaseUrl = "bukan-url",
            DrawerCodeCsv = "abc"
        };

        Assert.False(await vm.SaveAsync());
        Assert.True(vm.HasError);

        vm.ApiBaseUrl = "http://localhost:5050";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("pulsa drawer", vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        vm.DrawerCodeCsv = "27,112,0,64,240";
        vm.SelectedDisplayScaleIndex = 2; // EkstraBesar
        Assert.True(await vm.SaveAsync());
        Assert.Equal(PosDisplayScale.EkstraBesar, settings.DisplayScale);
    }

    [Fact]
    public void CartItemModel_FormatsStandingDistanceMeta_AndZebraParity()
    {
        var row = new CartItemModel
        {
            No = 2,
            KodeBarang = "BRG09",
            NamaBarang = "Susu UHT Full Cream 1L",
            SatuanDasar = "PCS",
            SatuanJual = "BOX",
            JmlKonversi = 12m,
            Qty = 2m,
            HargaSatuan = 180000m,
            DiskonPersen = 10m
        };
        row.RecalcSubtotal();

        Assert.True(row.IsEvenRow);
        Assert.True(row.HasLineDiscount);
        Assert.Contains("@ Rp 180.000 / BOX", row.UnitPriceMetaText);
        Assert.Contains("BRG09", row.UnitPriceMetaText);
        Assert.Contains("Hemat 10%", row.DiscountBadgeText);
        Assert.Equal("Rp 324.000", row.SubtotalFormatted);
    }

    [Fact]
    public async Task PaymentDialogViewModel_PreventsConcurrentDoubleSubmit_AndHandlesVoucherConflict()
    {
        var api = new FakeKasirApiClient { CreateSaleDelayMs = 80 };
        var session = new SessionState();
        var customer = new CustomerStatusModel { KodePelanggan = "M01", NamaPelanggan = "Budi", Poin = 50, StPoin = 1 };
        var cart = new List<CartItemModel>
        {
            new() { No = 1, KodeBarang = "B01", NamaBarang = "Kopi", Qty = 2, HargaSatuan = 25000m, Subtotal = 50000m }
        };

        using var vm = new PaymentDialogViewModel(
            api, session, "TOKO MARIS", "Kasir 1", customer, cart,
            subtotalItems: 50000m, initialGrandTotal: 50000m,
            activeCartPromo: null, activePendingNotrans: null, banks: []);

        // 1. Voucher conflict with invoice discount
        vm.DiskonPersenDouble = 10; // 10% invoice discount active
        vm.VoucherInput = "VCR10K";
        await vm.AddVoucherAsync();
        Assert.True(vm.HasVoucherConflict);
        Assert.Empty(vm.AppliedVouchers);

        vm.ConfirmClearDiscountAndApplyVoucher();
        Assert.False(vm.HasVoucherConflict);
        Assert.Equal(0, vm.DiskonPersenDouble);
        Assert.Single(vm.AppliedVouchers);

        // 2. Concurrent F12 double-submit guard
        vm.TunaiDouble = 50000;
        var t1 = vm.ProcessSaleAsync();
        var t2 = vm.ProcessSaleAsync();
        var results = await Task.WhenAll(t1, t2);

        Assert.Equal(1, api.CreateSaleCallCount);
        Assert.Single(results, x => x);
        Assert.NotNull(vm.CreatedSale);
    }

    [Fact]
    public async Task CloseShiftDialogViewModel_CalculatesSelisih_AndValidatesExpenseReason()
    {
        var api = new FakeKasirApiClient();
        var hw = new FakeHardwareBridge();
        var terminal = new TerminalSettings();
        var summary = new SetoranSummaryDto(
            "ST001", "K01", SaldoAwal: 100000m, TotalTrans: 250000m, TotalRetur: 0m,
            TotalPotongan: 0m, TotalBiaya: 0m, TotalKredit: 0m, TotalVoucher: 0m,
            TotalKartuKredit: 0m, TotalDebet: 0m, TotalPoin: 0m,
            ExpectedTunai: 250000m, ExpectedDrawer: 350000m);

        using var vm = new CloseShiftDialogViewModel(api, hw, terminal, "TOKO MARIS", "Kasir 1", summary);
        vm.LeftDenominations[0].JmlDouble = 3; // 3 x 100.000 = 300.000
        vm.ExpenseRows[0].NominalDouble = 50000; // 50.000 keluar tanpa keterangan

        Assert.Equal(0, vm.SelisihState); // 300k + 50k = 350k (pas)
        Assert.False(await vm.SubmitAsync()); // ditolak karena keterangan pengeluaran kosong
        Assert.True(vm.HasError);

        vm.ExpenseRows[0].Keterangan = "Beli galon & plastik";
        Assert.True(await vm.SubmitAsync());
        Assert.True(vm.ShiftClosed);
    }

    [Fact]
    public async Task ReturnSaleDialogViewModel_AutoSelectsPotongPiutangForUnpaidInvoice_AndRequiresSelection()
    {
        var api = new FakeKasirApiClient();
        using var vm = new ReturnSaleDialogViewModel(api, "TOKO MARIS", "Kasir 1", 40)
        {
            NoRefInput = "TS-KREDIT-01"
        };

        await vm.LoadInvoiceAsync();
        Assert.False(vm.IsEmpty);
        Assert.Equal(2, vm.SelectedMetodeIndex); // Auto-selects "Potong Piutang" when StatusTerbayar == 0

        // Submit without checking any row -> validation error
        Assert.False(await vm.SubmitAsync());
        Assert.True(vm.HasError);

        vm.Rows[0].IsChecked = true;
        vm.Rows[0].QtyDouble = 1;
        Assert.True(await vm.SubmitAsync());
        Assert.Equal("RET-001", vm.CreatedReturnNotrans);
        Assert.Contains("BUKTI RETUR PENJUALAN", vm.ReturnSummaryText);
    }

    // ─── Test Doubles ────────────────────────────────────────────────────────
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class FakeHardwareBridge : IHardwareBridgeService
    {
        public IReadOnlyList<string> GetInstalledPrinters() => ["POS-80"];
        public bool PrintRawEscPos(string printerName, byte[] data, out string? error) { error = null; return true; }
        public bool OpenCashDrawer(TerminalSettings settings, out string? error) { error = null; return true; }
    }

    private sealed class FakeKasirApiClient : IKasirApiClient
    {
        public int CreateSaleDelayMs { get; set; }
        public int CreateSaleCallCount;

        public void Dispose() { }
        public void SetBaseUrl(string baseUrl) { }
        public void SetBearerToken(string? token) { }
        public Task<ApiResult<bool>> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<UserSession>> LoginAsync(string usrId, string password, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ApiResult<string>> VerifySupervisorAsync(string usrId, string password, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "Supervisor"));
        public Task<ApiResult<StoreRuntimeSettings>> GetStoreSettingsAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<StoreRuntimeSettings>(true, new StoreRuntimeSettings()));
        public Task<ApiResult<ItemQuoteDto>> QuoteItemAsync(string code, decimal qty = 1, string? customer = null, string? unit = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ApiResult<List<ItemQuoteDto>>> SearchItemsAsync(string query, int limit = 30, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ItemQuoteDto>>(true, []));
        public Task<ApiResult<List<ItemQuoteDto>>> GetTopItemsAsync(int limit = 40, int days = 30, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ItemQuoteDto>>(true, []));
        public Task<ApiResult<List<UnitOption>>> GetItemUnitsAsync(string kodeBarang, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<UnitOption>>(true, []));
        public Task<ApiResult<CartPromoDto?>> EvaluateCartPromoAsync(decimal total, CancellationToken ct = default) => Task.FromResult(new ApiResult<CartPromoDto?>(true, null));
        public Task<ApiResult<CustomerStatusModel>> GetCustomerStatusAsync(string kodePelanggan, CancellationToken ct = default) => Task.FromResult(new ApiResult<CustomerStatusModel>(true, new CustomerStatusModel()));
        public Task<ApiResult<List<CustomerStatusModel>>> SearchCustomersAsync(string query, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<CustomerStatusModel>>(true, []));
        public Task<ApiResult<string>> RenewCustomerAsync(string kodePelanggan, int months = 12, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "2028-01-01"));
        public Task<ApiResult<List<BankOption>>> GetBanksAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<BankOption>>(true, []));

        public Task<ApiResult<VoucherCheckDto>> ValidateVoucherAsync(string kodeVoucher, CancellationToken ct = default) =>
            Task.FromResult(new ApiResult<VoucherCheckDto>(true, new VoucherCheckDto(kodeVoucher, 10000m, true, null)));

        public async Task<ApiResult<SaleCreatedDto>> CreateSaleAsync(object payload, CancellationToken ct = default)
        {
            Interlocked.Increment(ref CreateSaleCallCount);
            if (CreateSaleDelayMs > 0)
                await Task.Delay(CreateSaleDelayMs, ct);
            return new ApiResult<SaleCreatedDto>(true, new SaleCreatedDto("TS-001", 40000m, 0m, 50000m, 10000m, 1, 51, false, null));
        }

        public Task<ApiResult<ReceiptData>> GetReceiptPayloadAsync(string notrans, CancellationToken ct = default) => Task.FromResult(new ApiResult<ReceiptData>(true, new ReceiptData()));
        public Task<ApiResult<List<PendingSummaryDto>>> GetPendingListAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<PendingSummaryDto>>(true, []));
        public Task<ApiResult<(string KodePelanggan, string NamaPelanggan, string CaraBayar, List<PendingLineDto> Items)>> GetPendingDetailAsync(string notrans, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ApiResult<string>> SavePendingAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "TP12202600001"));
        public Task<ApiResult<bool>> DeletePendingAsync(string notrans, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<ActiveShiftInfo?>> GetActiveShiftAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<ActiveShiftInfo?>(true, null));
        public Task<ApiResult<ActiveShiftInfo>> OpenShiftAsync(decimal saldoAwal, CancellationToken ct = default) => Task.FromResult(new ApiResult<ActiveShiftInfo>(true, new ActiveShiftInfo { Notrans = "SH01", SaldoAwal = saldoAwal }));
        public Task<ApiResult<SetoranSummaryDto>> GetShiftSummaryAsync(string notrans, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ApiResult<decimal>> CloseShiftDepositAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<decimal>(true, 0m));
        public Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchRecentSalesAsync(string? query, int limit = 30, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<(string, string, string, decimal)>>(true, []));
        public Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchSalesByDateAsync(string? query, DateTime? from, DateTime? to, int limit = 50, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<(string, string, string, decimal)>>(true, []));
        public Task<ApiResult<List<ReturnableLineDto>>> GetReturnableItemsAsync(string notrans, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ReturnableLineDto>>(true, []));

        public Task<ApiResult<ReturnableInvoiceDto>> GetReturnableInvoiceAsync(string notrans, CancellationToken ct = default) =>
            Task.FromResult(new ApiResult<ReturnableInvoiceDto>(true, new ReturnableInvoiceDto(
                new ReturnableInvoiceHeaderDto(notrans, "2026-12-26", "Andi", "Kredit", StatusTerbayar: 0),
                [new ReturnableLineDto("B01", "Kopi Arabika", "PCS", 3m, 0m, 3m, 20000m)])));

        public Task<ApiResult<string>> CreateSaleReturnAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "RET-001"));
        public Task<ApiResult<bool>> SetCustomerExpiredAsync(string kodePelanggan, DateTime expiredDate, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<bool>> AdjustCustomerPointsAsync(string kodePelanggan, int newPoin, string keterangan, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<string>> UpsertCustomerAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "OK"));
        public Task<ApiResult<List<LoyaltyHistoryRow>>> GetCustomerLoyaltyHistoryAsync(string kodePelanggan, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<LoyaltyHistoryRow>>(true, []));
        public Task<ApiResult<List<RewardItemDto>>> GetRewardItemsAsync(string type, string? query = null, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<RewardItemDto>>(true, []));
        public Task<ApiResult<string>> RedeemPointsForItemsAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "TP-001"));
        public Task<ApiResult<(string KodeVoucher, decimal Nilai, string TglAkhir, int SisaPoin)>> RedeemPointsForVoucherAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<(string, decimal, string, int)>(true, ("VCR1", 10000m, "2027-01-01", 0)));
        public Task<ApiResult<string>> GiveGiftAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "HD-001"));
        public Task<ApiResult<List<PettyCashRow>>> GetPettyCashAsync(string kelompok, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<PettyCashRow>>(true, []));
        public Task<ApiResult<string>> AddPettyCashAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "PC-001"));
        public Task<ApiResult<bool>> TransferCashAsync(string fromKelompok, string toKelompok, decimal nominal, string keterangan, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<List<ReceivableRow>>> GetReceivablesAsync(string? customer = null, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ReceivableRow>>(true, []));
        public Task<ApiResult<bool>> PayReceivableAsync(string notrans, object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<bool>> BatchPayReceivablesAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<List<BundleDto>>> GetBundlesAsync(string? query = null, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<BundleDto>>(true, []));
        public Task<ApiResult<string>> CreateInternalUsageAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "PK-001"));
        public Task<ApiResult<List<ServiceOrderRow>>> GetServiceOrdersAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ServiceOrderRow>>(true, []));
        public Task<ApiResult<List<ServiceCatalogRow>>> GetServiceCatalogAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ServiceCatalogRow>>(true, []));
        public Task<ApiResult<string>> CreateServiceOrderAsync(object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, "SV-001"));
        public Task<ApiResult<bool>> UpdateServiceOrderAsync(string notrans, object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<List<ServiceInstallmentRow>>> GetServiceInstallmentsAsync(string notrans, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<ServiceInstallmentRow>>(true, []));
        public Task<ApiResult<bool>> PayServiceInstallmentAsync(string notrans, object payload, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
        public Task<ApiResult<List<VoucherListRow>>> GetVouchersAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<VoucherListRow>>(true, []));
        public Task<ApiResult<List<PromoSummaryRow>>> GetPromosSummaryAsync(CancellationToken ct = default) => Task.FromResult(new ApiResult<List<PromoSummaryRow>>(true, []));
        public Task<ApiResult<List<GudangStockRow>>> GetGudangStockByItemAsync(string kodeBarang, CancellationToken ct = default) => Task.FromResult(new ApiResult<List<GudangStockRow>>(true, []));
        public Task<ApiResult<string>> GetItemImageUrl(string kodeBarang, CancellationToken ct = default) => Task.FromResult(new ApiResult<string>(true, ""));
        public Task<ApiResult<bool>> SaveTerminalSettingsAsync(TerminalSettings settings, CancellationToken ct = default) => Task.FromResult(new ApiResult<bool>(true, true));
    }
}
