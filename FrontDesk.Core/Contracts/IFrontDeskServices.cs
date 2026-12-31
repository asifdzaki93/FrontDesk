using FrontDesk.Core.Models;

namespace FrontDesk.Core.Contracts;

public sealed record ApiResult<T>(bool Success, T? Data, string? Error = null);

public sealed record SupervisorAuthResult(string SupervisorName, string SupervisorId, string OverrideToken);

public interface ISessionState
{
    UserSession? CurrentUser { get; set; }
    ActiveShiftInfo? ActiveShift { get; set; }
    StoreRuntimeSettings StoreSettings { get; set; }
    TerminalSettings Terminal { get; set; }
    bool IsAuthenticated { get; }
    void Clear();
}

public interface IKasirApiClient : IDisposable
{
    void SetBaseUrl(string baseUrl);
    void SetBearerToken(string? token);
    Task<ApiResult<bool>> CheckHealthAsync(CancellationToken ct = default);
    Task<ApiResult<UserSession>> LoginAsync(string usrId, string password, CancellationToken ct = default);
    Task<ApiResult<string>> VerifySupervisorAsync(string usrId, string password, CancellationToken ct = default);
    async Task<ApiResult<SupervisorAuthResult>> VerifySupervisorDetailAsync(string usrId, string password, CancellationToken ct = default)
    {
        var r = await VerifySupervisorAsync(usrId, password, ct);
        return r.Success && r.Data is not null
            ? new ApiResult<SupervisorAuthResult>(true, new SupervisorAuthResult(r.Data, usrId, string.Empty))
            : new ApiResult<SupervisorAuthResult>(false, null, r.Error);
    }
    Task<ApiResult<bool>> RecordPosAuditEventAsync(string target, string keterangan, string aksi = "OVERRIDE", string? supervisorOverrideToken = null, CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<bool>(true, true));
    Task<ApiResult<StoreRuntimeSettings>> GetStoreSettingsAsync(CancellationToken ct = default);
    Task<ApiResult<ItemQuoteDto>> QuoteItemAsync(string code, decimal qty = 1, string? customer = null, string? unit = null, CancellationToken ct = default);
    Task<ApiResult<List<ItemQuoteDto>>> SearchItemsAsync(string query, int limit = 30, CancellationToken ct = default);
    Task<ApiResult<List<ItemQuoteDto>>> SearchItemsAsync(string query, int limit, string? searchBy, CancellationToken ct = default) =>
        SearchItemsAsync(query, limit, ct);
    Task<ApiResult<List<ItemQuoteDto>>> GetTopItemsAsync(int limit = 40, int days = 30, CancellationToken ct = default);
    Task<ApiResult<List<UnitOption>>> GetItemUnitsAsync(string kodeBarang, CancellationToken ct = default);
    Task<ApiResult<CartPromoDto?>> EvaluateCartPromoAsync(decimal total, CancellationToken ct = default);
    Task<ApiResult<CustomerStatusModel>> GetCustomerStatusAsync(string kodePelanggan, CancellationToken ct = default);
    Task<ApiResult<List<CustomerStatusModel>>> SearchCustomersAsync(string query, CancellationToken ct = default);
    Task<ApiResult<string>> GetNextCustomerCodeAsync(CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<string>(true, "C0001"));
    Task<ApiResult<byte[]>> DownloadCompanyLogoAsync(CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
    Task<ApiResult<string>> RenewCustomerAsync(string kodePelanggan, int months = 12, CancellationToken ct = default);
    Task<ApiResult<List<BankOption>>> GetBanksAsync(CancellationToken ct = default);
    Task<ApiResult<VoucherCheckDto>> ValidateVoucherAsync(string kodeVoucher, CancellationToken ct = default);
    Task<ApiResult<SaleCreatedDto>> CreateSaleAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<ReceiptData>> GetReceiptPayloadAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<List<PendingSummaryDto>>> GetPendingListAsync(CancellationToken ct = default);
    Task<ApiResult<(string KodePelanggan, string NamaPelanggan, string CaraBayar, List<PendingLineDto> Items)>> GetPendingDetailAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<string>> SavePendingAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<bool>> DeletePendingAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<ActiveShiftInfo?>> GetActiveShiftAsync(CancellationToken ct = default);
    Task<ApiResult<ActiveShiftInfo>> OpenShiftAsync(decimal saldoAwal, CancellationToken ct = default);
    Task<ApiResult<SetoranSummaryDto>> GetShiftSummaryAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<decimal>> CloseShiftDepositAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchRecentSalesAsync(string? query, int limit = 30, CancellationToken ct = default);
    Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchSalesByDateAsync(string? query, DateTime? from, DateTime? to, int limit = 50, CancellationToken ct = default);
    Task<ApiResult<List<ReturnableLineDto>>> GetReturnableItemsAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<ReturnableInvoiceDto>> GetReturnableInvoiceAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<string>> CreateSaleReturnAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<bool>> SetCustomerExpiredAsync(string kodePelanggan, DateTime expiredDate, CancellationToken ct = default);
    Task<ApiResult<bool>> AdjustCustomerPointsAsync(string kodePelanggan, int newPoin, string keterangan, CancellationToken ct = default);
    Task<ApiResult<string>> UpsertCustomerAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<List<LoyaltyHistoryRow>>> GetCustomerLoyaltyHistoryAsync(string kodePelanggan, CancellationToken ct = default);
    Task<ApiResult<List<RewardItemDto>>> GetRewardItemsAsync(string type, string? query = null, CancellationToken ct = default);
    Task<ApiResult<string>> RedeemPointsForItemsAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<(string KodeVoucher, decimal Nilai, string TglAkhir, int SisaPoin)>> RedeemPointsForVoucherAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<string>> GiveGiftAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<List<PettyCashRow>>> GetPettyCashAsync(string kelompok, CancellationToken ct = default);
    Task<ApiResult<string>> AddPettyCashAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<bool>> TransferCashAsync(string fromKelompok, string toKelompok, decimal nominal, string keterangan, CancellationToken ct = default);
    Task<ApiResult<List<ReceivableRow>>> GetReceivablesAsync(string? customer = null, CancellationToken ct = default);
    Task<ApiResult<bool>> PayReceivableAsync(string notrans, object payload, CancellationToken ct = default);
    Task<ApiResult<bool>> BatchPayReceivablesAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<List<BundleDto>>> GetBundlesAsync(string? query = null, CancellationToken ct = default);
    Task<ApiResult<string>> CreateInternalUsageAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<List<ServiceOrderRow>>> GetServiceOrdersAsync(CancellationToken ct = default);
    Task<ApiResult<List<ServiceCatalogRow>>> GetServiceCatalogAsync(CancellationToken ct = default);
    Task<ApiResult<string>> CreateServiceOrderAsync(object payload, CancellationToken ct = default);
    Task<ApiResult<bool>> UpdateServiceOrderAsync(string notrans, object payload, CancellationToken ct = default);
    Task<ApiResult<List<ServiceInstallmentRow>>> GetServiceInstallmentsAsync(string notrans, CancellationToken ct = default);
    Task<ApiResult<bool>> PayServiceInstallmentAsync(string notrans, object payload, CancellationToken ct = default);
    Task<ApiResult<List<VoucherListRow>>> GetVouchersAsync(CancellationToken ct = default);
    Task<ApiResult<List<PromoSummaryRow>>> GetPromosSummaryAsync(CancellationToken ct = default);
    Task<ApiResult<List<GudangStockRow>>> GetGudangStockByItemAsync(string kodeBarang, CancellationToken ct = default);
    Task<ApiResult<string>> GetItemImageUrl(string kodeBarang, CancellationToken ct = default);
    Task<ApiResult<bool>> SaveTerminalSettingsAsync(TerminalSettings settings, CancellationToken ct = default);
    Task<ApiResult<byte[]>> DownloadSalePdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
    Task<ApiResult<byte[]>> DownloadDeliveryNotePdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
    Task<ApiResult<byte[]>> DownloadReturnPdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
    Task<ApiResult<byte[]>> DownloadDepositPdfAsync(string notrans, CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
    Task<ApiResult<byte[]>> DownloadBarcodeLabelPdfAsync(object requestBody, CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<byte[]>(false, null, "Belum didukung."));
}

public interface IHardwareBridgeService
{
    IReadOnlyList<string> GetInstalledPrinters();
    bool PrintRawEscPos(string printerName, byte[] data, out string? error);
    bool OpenCashDrawer(TerminalSettings settings, out string? error);
}

public interface ISessionRecoveryService
{
    void MarkSessionStarted(string usrId, string? activeShiftNotrans);
    void UpdateActiveShift(string usrId, string? activeShiftNotrans);
    void MarkSessionCleanExit();
    bool WasLastSessionAbrupt(string usrId, out SessionRunMarker? marker);
    void SaveCartDraft(CartDraftSnapshot draft);
    CartDraftSnapshot? LoadCartDraft(string usrId);
    void ClearCartDraft(string usrId);
}
