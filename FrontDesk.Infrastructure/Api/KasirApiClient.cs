using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;

namespace FrontDesk.Infrastructure.Api;

public sealed class KasirApiClient : IKasirApiClient
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private volatile string _baseUrl;
    private volatile string? _bearerToken;
    private bool _disposed;

    public KasirApiClient(string baseUrl = "http://localhost:5050", HttpClient? httpClient = null)
    {
        _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? "http://localhost:5050" : baseUrl).Trim().TrimEnd('/');
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            _ownsHttp = true;
        }
    }

    public void SetBaseUrl(string baseUrl)
    {
        if (!string.IsNullOrWhiteSpace(baseUrl))
            _baseUrl = baseUrl.Trim().TrimEnd('/');
    }

    public void SetBearerToken(string? token)
    {
        _bearerToken = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsHttp)
            _http.Dispose();
    }

    private async Task<ApiResult<JsonElement>> SendAsync(HttpMethod method, string relativeUrl, object? body = null, CancellationToken ct = default)
    {
        try
        {
            var fullUrl = $"{_baseUrl}/{relativeUrl.TrimStart('/')}";
            using var req = new HttpRequestMessage(method, fullUrl);
            var token = _bearerToken;
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            if (body is not null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
                return new ApiResult<JsonElement>(resp.IsSuccessStatusCode, default, resp.IsSuccessStatusCode ? null : $"HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement.Clone();
            bool ok = TryGetBool(root, "success", resp.IsSuccessStatusCode);
            string? err = TryGetString(root, "error");
            if (!ok)
                return new ApiResult<JsonElement>(false, default, err ?? $"HTTP {(int)resp.StatusCode}");

            var data = TryGetProp(root, "data", out var d) ? d : root;
            return new ApiResult<JsonElement>(true, data);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new ApiResult<JsonElement>(false, default, "Permintaan dibatalkan.");
        }
        catch (TaskCanceledException)
        {
            return new ApiResult<JsonElement>(false, default, "Koneksi ke server timeout (20 detik).");
        }
        catch (Exception ex)
        {
            return new ApiResult<JsonElement>(false, default, ex.Message);
        }
    }

    public async Task<ApiResult<bool>> CheckHealthAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/app/health", ct: ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<UserSession>> LoginAsync(string usrId, string password, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/auth/login", new { usrId, password }, ct);
        if (!r.Success) return new ApiResult<UserSession>(false, null, r.Error);

        var session = new UserSession
        {
            Token = TryGetString(r.Data, "token") ?? string.Empty
        };
        if (TryGetProp(r.Data, "user", out var u))
        {
            session.UsrId = TryGetString(u, "usrId") ?? usrId;
            session.KodeKaryawan = TryGetString(u, "kodeKaryawan") ?? usrId;
            session.NamaKaryawan = TryGetString(u, "namaKaryawan") ?? usrId;
            session.UsrLevel = TryGetString(u, "usrLevel") ?? "Kasir";
        }
        if (TryGetProp(r.Data, "menus", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in mArr.EnumerateArray())
            {
                var id = TryGetString(m, "idMenu") ?? TryGetString(m, "IDMENU");
                if (!string.IsNullOrWhiteSpace(id)) session.AllowedMenus.Add(id.Trim());
            }
        }
        SetBearerToken(session.Token);
        return new ApiResult<UserSession>(true, session);
    }

    public async Task<ApiResult<string>> VerifySupervisorAsync(string usrId, string password, CancellationToken ct = default)
    {
        var r = await VerifySupervisorDetailAsync(usrId, password, ct);
        return r.Success && r.Data is not null
            ? new ApiResult<string>(true, r.Data.SupervisorName)
            : new ApiResult<string>(false, null, r.Error);
    }

    public async Task<ApiResult<SupervisorAuthResult>> VerifySupervisorDetailAsync(string usrId, string password, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/auth/verify-supervisor", new { usrId, password }, ct);
        if (!r.Success) return new ApiResult<SupervisorAuthResult>(false, null, r.Error);
        var name = TryGetString(r.Data, "supervisorName") ?? usrId;
        var supId = TryGetString(r.Data, "supervisorId") ?? usrId;
        var tok = TryGetString(r.Data, "overrideToken") ?? string.Empty;
        return new ApiResult<SupervisorAuthResult>(true, new SupervisorAuthResult(name, supId, tok));
    }

    public async Task<ApiResult<bool>> RecordPosAuditEventAsync(
        string target,
        string keterangan,
        string aksi = "OVERRIDE",
        string? supervisorOverrideToken = null,
        CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/audit-event", new
        {
            target,
            keterangan,
            aksi,
            supervisorOverrideToken
        }, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<StoreRuntimeSettings>> GetStoreSettingsAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/app/settings", ct: ct);
        if (!r.Success) return new ApiResult<StoreRuntimeSettings>(false, null, r.Error);
        var d = r.Data;
        var maxCariRaw = TryGetInt(d, "maxCari", 100);
        return new ApiResult<StoreRuntimeSettings>(true, new StoreRuntimeSettings
        {
            NamaPerusahaan = TryGetString(d, "NAMA_PERUSAHAAN") ?? "SIMPOS",
            Alamat = TryGetString(d, "ALAMAT") ?? string.Empty,
            Telp = TryGetString(d, "TELP") ?? string.Empty,
            GudangPenjualan = TryGetString(d, "GUDANG_PENJUALAN") ?? "GD01",
            HeaderStruk1 = TryGetString(d, "FAKTUR_HEADER1") ?? string.Empty,
            HeaderStruk2 = TryGetString(d, "FAKTUR_HEADER2") ?? string.Empty,
            HeaderStruk3 = TryGetString(d, "headerStruk3") ?? string.Empty,
            FooterStruk1 = TryGetString(d, "FAKTUR_FOOTER1") ?? "Terima Kasih Atas Kunjungan Anda",
            FooterStruk2 = TryGetString(d, "FAKTUR_FOOTER2") ?? string.Empty,
            FooterStruk3 = TryGetString(d, "FAKTUR_FOOTER3") ?? string.Empty,
            PromoNote = TryGetString(d, "PROMO_NOTE") ?? string.Empty,
            AutoCetakStruk = TryGetBoolFlag(d, "autoCetakStruk", false),
            CetakLogoStruk = TryGetBoolFlag(d, "cetakLogoStruk", false),
            HasCompanyLogo = !string.IsNullOrWhiteSpace(TryGetString(d, "companyLogoFile")),
            UkuranKertasStruk = string.IsNullOrWhiteSpace(TryGetString(d, "ukuranKertasStruk")) ? "58" : TryGetString(d, "ukuranKertasStruk")!,
            AktifMultiSatuan = TryGetBoolFlag(d, "aktifMultiSatuan", true),
            TampilHrgGrosir = TryGetBoolFlag(d, "tampilHrgGrosir", false),
            TampilBhpTransaksi = TryGetBoolFlag(d, "tampilBhpTransaksi", false),
            PelangganDefault = string.IsNullOrWhiteSpace(TryGetString(d, "pelangganDefault")) ? "Tunai" : TryGetString(d, "pelangganDefault")!,
            MasaAktifMemberBulan = Math.Max(1m, TryGetDecimal(d, "masaAktifMemberBulan", 12m)),
            HadiahMember = TryGetBoolFlag(d, "HADIAH_MEMBER", false),
            MaxCari = Math.Clamp(maxCariRaw <= 0 ? 100 : maxCariRaw, 10, 500),
            IdPencarian = string.IsNullOrWhiteSpace(TryGetString(d, "ID_PENCARIAN")) ? "NAMA" : TryGetString(d, "ID_PENCARIAN")!.ToUpperInvariant(),
            BarcodeSmKode = TryGetBoolFlag(d, "BARCODE_SM_KODE", true),
            AktifKas = TryGetBoolFlag(d, "AKTIFKAS", false),
            UsrLogin = TryGetBoolFlag(d, "USR_LOGIN", true),
            AktifAndroidOnline = TryGetBoolFlag(d, "aktifAndroidOnline", false),
            AktifSetoranKasir = TryGetBoolFlag(d, "AKTIFSETORANKASIR", true),
            AktifPromo = TryGetBoolFlag(d, "AKTIF_PROMO", true),
            AktifLevel = TryGetBoolFlag(d, "AKTIF_LEVEL", true),
            IjinStokMin = TryGetBoolFlag(d, "IJIN_STOKMIN", true),
            IjinUserUpdateJual = TryGetBoolFlag(d, "IJIN_USER_UPDATE_JUAL", false),
            IjinUserUpdateDiskon = TryGetBoolFlag(d, "IJIN_USER_UPDATE_DISKON", false),
            NilaiPoin = TryGetDecimal(d, "NILAI_POIN"),
            MinBeliVoucher = TryGetDecimal(d, "MIN_BELI_VOUCHER"),
            Pembulatan = TryGetDecimal(d, "PEMBULATAN"),
            ModePembulatan = string.IsNullOrWhiteSpace(TryGetString(d, "modePembulatan")) ? "KEATAS" : TryGetString(d, "modePembulatan")!.ToUpperInvariant(),
            PpnPersen = TryGetDecimal(d, "ppnPersen"),
            FieldNamaStruk = TryGetInt(d, "FIELDNAMASTRUK", 0),
            BlockBelowCost = TryGetBoolFlag(d, "blockBelowCost", false),
            ProteksiDeleteKasir = TryGetBoolFlag(d, "proteksiDeleteKasir", false),
            UpdateJmlBarangSama = TryGetBoolFlag(d, "updateJmlBarangSama", true),
            KonfirmasiCetak = TryGetBoolFlag(d, "KONFIRMASI_CETAK", true),
            AktifHargaBertingkat = TryGetBoolFlag(d, "aktifHargaBertingkat", true),
            AktifDualDisplay = TryGetBoolFlag(d, "aktifDualDisplay", false)
        });
    }

    public async Task<ApiResult<ItemQuoteDto>> QuoteItemAsync(string code, decimal qty = 1, string? customer = null, string? unit = null, CancellationToken ct = default)
    {
        var qs = $"api/pos/quote?code={Uri.EscapeDataString(code)}&qty={qty.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrWhiteSpace(customer)) qs += $"&customer={Uri.EscapeDataString(customer)}";
        if (!string.IsNullOrWhiteSpace(unit)) qs += $"&unit={Uri.EscapeDataString(unit)}";
        var r = await SendAsync(HttpMethod.Get, qs, ct: ct);
        if (!r.Success) return new ApiResult<ItemQuoteDto>(false, null, r.Error);
        var d = r.Data;
        var wholesaleTiers = new List<WholesaleTierDto>();
        if (TryGetProp(d, "wholesaleTiers", out var tiersEl) && tiersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tiersEl.EnumerateArray())
            {
                decimal pr = TryGetDecimal(t, "harga");
                if (pr <= 0m) continue;
                wholesaleTiers.Add(new WholesaleTierDto(
                    TryGetInt(t, "tier", wholesaleTiers.Count + 1),
                    TryGetInt(t, "minQty", 0),
                    TryGetInt(t, "maxQty", 0),
                    pr));
            }
        }
        return new ApiResult<ItemQuoteDto>(true, new ItemQuoteDto(
            TryGetString(d, "kodeBarang") ?? string.Empty,
            TryGetString(d, "namaBarang") ?? string.Empty,
            TryGetString(d, "satuanDasar") ?? TryGetString(d, "satuan") ?? "PCS",
            TryGetString(d, "satuan") ?? "PCS",
            Math.Max(1m, TryGetDecimal(d, "jmlKonversi", 1m)),
            TryGetDecimal(d, "qty", qty),
            TryGetDecimal(d, "hargaBeli"),
            TryGetDecimal(d, "hargaSatuan"),
            TryGetDecimal(d, "diskonPersen"),
            TryGetDecimal(d, "diskonNominal"),
            TryGetDecimal(d, "subtotal"),
            TryGetDecimal(d, "stokAkhir"),
            TryGetString(d, "sumberHarga") ?? "Normal",
            TryGetString(d, "kodeBarangBonus"),
            TryGetString(d, "namaBarangBonus"),
            0m,
            TryGetInt(d, "dptVoucher", 1),
            wholesaleTiers));
    }

    public Task<ApiResult<List<ItemQuoteDto>>> SearchItemsAsync(string query, int limit = 30, CancellationToken ct = default) =>
        SearchItemsAsync(query, limit, searchBy: null, ct);

    public async Task<ApiResult<List<ItemQuoteDto>>> SearchItemsAsync(string query, int limit, string? searchBy, CancellationToken ct = default)
    {
        var qs = $"api/master/items?q={Uri.EscapeDataString(query ?? "")}&limit={limit}";
        if (!string.IsNullOrWhiteSpace(searchBy))
            qs += $"&searchBy={Uri.EscapeDataString(searchBy)}";
        var r = await SendAsync(HttpMethod.Get, qs, ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array)
            return new ApiResult<List<ItemQuoteDto>>(false, null, r.Error);

        var list = new List<ItemQuoteDto>();
        foreach (var it in r.Data.EnumerateArray())
        {
            var sat = TryGetString(it, "SATUAN") ?? "PCS";
            var hj = TryGetDecimal(it, "HRG_JUAL");
            var tiers = ParseWholesaleTiersFromCatalogRow(it);
            list.Add(new ItemQuoteDto(
                TryGetString(it, "KODE_BARANG") ?? string.Empty,
                TryGetString(it, "NAMA_BARANG") ?? string.Empty,
                sat, sat, 1m, 1m,
                TryGetDecimal(it, "HRG_BELI"),
                hj, 0m, 0m, hj,
                TryGetDecimal(it, "STOK_AKHIR"),
                "Normal", null, null,
                0m,
                TryGetInt(it, "DPT_VOUCHER", 1),
                tiers));
        }
        return new ApiResult<List<ItemQuoteDto>>(true, list);
    }

    private static List<WholesaleTierDto> ParseWholesaleTiersFromCatalogRow(JsonElement it)
    {
        var list = new List<WholesaleTierDto>();
        if (TryGetProp(it, "TIERS", out var tiersEl) && tiersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tiersEl.EnumerateArray())
            {
                decimal hrg = TryGetDecimal(t, "harga", TryGetDecimal(t, "HRG"));
                if (hrg <= 0m) continue;
                list.Add(new WholesaleTierDto(
                    TryGetInt(t, "level", TryGetInt(t, "tier", list.Count + 1)),
                    TryGetInt(t, "minQty", TryGetInt(t, "min", 0)),
                    TryGetInt(t, "maxQty", TryGetInt(t, "max", 0)),
                    hrg));
            }
        }
        else
        {
            for (int i = 1; i <= 5; i++)
            {
                decimal hrg = TryGetDecimal(it, $"HRGTINGKAT{i}");
                if (hrg <= 0m) continue;
                list.Add(new WholesaleTierDto(
                    i,
                    TryGetInt(it, $"HTINGKAT{i}MIN", 0),
                    TryGetInt(it, $"HTINGKAT{i}MAX", 0),
                    hrg));
            }
        }
        return list;
    }

    public async Task<ApiResult<List<ItemQuoteDto>>> GetTopItemsAsync(int limit = 40, int days = 30, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/top-items?limit={limit}&days={days}", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array)
            return new ApiResult<List<ItemQuoteDto>>(false, null, r.Error);

        var list = new List<ItemQuoteDto>();
        foreach (var it in r.Data.EnumerateArray())
        {
            var sat = TryGetString(it, "SATUAN") ?? "PCS";
            var hj = TryGetDecimal(it, "HRG_JUAL");
            list.Add(new ItemQuoteDto(
                TryGetString(it, "KODE_BARANG") ?? string.Empty,
                TryGetString(it, "NAMA_BARANG") ?? string.Empty,
                sat, sat, 1m, 1m,
                TryGetDecimal(it, "HRG_BELI"),
                hj, 0m, 0m, hj,
                TryGetDecimal(it, "STOK_AKHIR"),
                "Terlaris", null, null,
                TryGetDecimal(it, "QTY_TERJUAL")));
        }
        return new ApiResult<List<ItemQuoteDto>>(true, list);
    }

    public async Task<ApiResult<List<UnitOption>>> GetItemUnitsAsync(string kodeBarang, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/master/items/{Uri.EscapeDataString(kodeBarang)}", ct: ct);
        if (!r.Success) return new ApiResult<List<UnitOption>>(false, null, r.Error);

        var list = new List<UnitOption>();
        if (TryGetProp(r.Data, "item", out var itemEl))
        {
            var baseSat = TryGetString(itemEl, "SATUAN") ?? "PCS";
            list.Add(new UnitOption(baseSat, 1m, TryGetDecimal(itemEl, "HRG_JUAL")));
        }
        if (TryGetProp(r.Data, "konversiSatuan", out var convArr) && convArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in convArr.EnumerateArray())
            {
                var sat = TryGetString(c, "KODE_SATUAN");
                if (string.IsNullOrWhiteSpace(sat)) continue;
                list.Add(new UnitOption(sat, Math.Max(1m, TryGetDecimal(c, "JML_KONVERSI", 1m)), TryGetDecimal(c, "HRG_PERSATUAN")));
            }
        }
        return new ApiResult<List<UnitOption>>(true, list);
    }

    public async Task<ApiResult<CartPromoDto?>> EvaluateCartPromoAsync(decimal total, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/cart-promo?total={total.ToString(System.Globalization.CultureInfo.InvariantCulture)}", ct: ct);
        if (!r.Success || r.Data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return new ApiResult<CartPromoDto?>(r.Success, null, r.Error);

        var d = r.Data;
        return new ApiResult<CartPromoDto?>(true, new CartPromoDto(
            TryGetString(d, "kodePromo") ?? string.Empty,
            TryGetString(d, "operator") ?? ">=",
            TryGetDecimal(d, "nominalMinimal"),
            TryGetDecimal(d, "potonganPersen"),
            TryGetString(d, "kodeBarangBonus"),
            TryGetString(d, "namaBarangBonus")));
    }

    public async Task<ApiResult<CustomerStatusModel>> GetCustomerStatusAsync(string kodePelanggan, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/customers/{Uri.EscapeDataString(kodePelanggan)}/status", ct: ct);
        if (!r.Success) return new ApiResult<CustomerStatusModel>(false, null, r.Error);
        var d = r.Data;
        return new ApiResult<CustomerStatusModel>(true, new CustomerStatusModel
        {
            KodePelanggan = TryGetString(d, "kodePelanggan") ?? kodePelanggan,
            NamaPelanggan = TryGetString(d, "namaPelanggan") ?? kodePelanggan,
            Alamat = TryGetString(d, "alamat") ?? string.Empty,
            Kota = TryGetString(d, "kota") ?? string.Empty,
            NoTlp = TryGetString(d, "noTlp") ?? string.Empty,
            NoHp = TryGetString(d, "noHp") ?? string.Empty,
            Email = TryGetString(d, "email") ?? string.Empty,
            TglLahir = TryGetString(d, "tglLahir"),
            PLevel = TryGetString(d, "pLevel") ?? string.Empty,
            Poin = TryGetInt(d, "poin", 0),
            StPoin = TryGetInt(d, "stPoin", 0),
            Expired = TryGetString(d, "expired"),
            IsExpired = TryGetBool(d, "isExpired", false),
            IsBirthdayToday = TryGetBool(d, "isBirthdayToday", false),
            Age = TryGetProp(d, "age", out var ageEl) && ageEl.ValueKind == JsonValueKind.Number ? ageEl.GetInt32() : null,
            BatasKredit = TryGetDecimal(d, "batasKredit"),
            PiutangBerjalan = TryGetDecimal(d, "piutangBerjalan"),
            SisaBatasKredit = TryGetDecimal(d, "sisaBatasKredit")
        });
    }

    public async Task<ApiResult<List<CustomerStatusModel>>> SearchCustomersAsync(string query, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/master/customers?q={Uri.EscapeDataString(query ?? "")}&limit=40", ct: ct);
        if (!r.Success) return new ApiResult<List<CustomerStatusModel>>(false, null, r.Error);
        var list = new List<CustomerStatusModel>();
        var arr = r.Data.ValueKind == JsonValueKind.Array ? r.Data : (TryGetProp(r.Data, "items", out var itEl) ? itEl : default);
        if (arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in arr.EnumerateArray())
            {
                list.Add(new CustomerStatusModel
                {
                    KodePelanggan = TryGetString(c, "kodePelanggan") ?? TryGetString(c, "KODE_PELANGGAN") ?? string.Empty,
                    NamaPelanggan = TryGetString(c, "namaPelanggan") ?? TryGetString(c, "NAMA_PELANGGAN") ?? string.Empty,
                    PLevel = TryGetString(c, "pLevel") ?? TryGetString(c, "PLEVEL") ?? string.Empty,
                    Poin = TryGetInt(c, "poin", TryGetInt(c, "POIN", 0))
                });
            }
        }
        return new ApiResult<List<CustomerStatusModel>>(true, list);
    }

    public async Task<ApiResult<string>> RenewCustomerAsync(string kodePelanggan, int months = 12, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/pos/customers/{Uri.EscapeDataString(kodePelanggan)}/renew?months={months}", ct: ct);
        if (!r.Success) return new ApiResult<string>(false, null, r.Error);
        return new ApiResult<string>(true, TryGetString(r.Data, "newExpired") ?? string.Empty);
    }

    public async Task<ApiResult<List<BankOption>>> GetBanksAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/master/banks", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array)
            return new ApiResult<List<BankOption>>(false, null, r.Error);
        var list = new List<BankOption>();
        foreach (var b in r.Data.EnumerateArray())
        {
            var kd = TryGetString(b, "KODE_BANK") ?? string.Empty;
            var nm = TryGetString(b, "NAMA_BANK") ?? kd;
            list.Add(new BankOption(kd, nm, TryGetDecimal(b, "BIAYA_ADMIN")));
        }
        return new ApiResult<List<BankOption>>(true, list);
    }

    public async Task<ApiResult<VoucherCheckDto>> ValidateVoucherAsync(string kodeVoucher, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/vouchers/{Uri.EscapeDataString(kodeVoucher.Trim())}", ct: ct);
        if (!r.Success) return new ApiResult<VoucherCheckDto>(false, new VoucherCheckDto(kodeVoucher, 0m, false, r.Error), r.Error);
        decimal nilai = TryGetDecimal(r.Data, "NILAI", TryGetDecimal(r.Data, "nilai"));
        return new ApiResult<VoucherCheckDto>(true, new VoucherCheckDto(kodeVoucher.Trim(), nilai, true, null));
    }

    public async Task<ApiResult<SaleCreatedDto>> CreateSaleAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/sales", payload, ct);
        if (!r.Success) return new ApiResult<SaleCreatedDto>(false, null, r.Error);
        var d = r.Data;
        return new ApiResult<SaleCreatedDto>(true, new SaleCreatedDto(
            TryGetString(d, "notrans") ?? string.Empty,
            TryGetDecimal(d, "totalTrans"),
            TryGetDecimal(d, "totalKredit"),
            TryGetDecimal(d, "dibayar"),
            TryGetDecimal(d, "kembalian"),
            TryGetInt(d, "poinDidapat", 0),
            TryGetInt(d, "totalPoinPelanggan", 0),
            TryGetBool(d, "getVoucher", false),
            TryGetString(d, "getVoucherKode")));
    }

    public async Task<ApiResult<ReceiptData>> GetReceiptPayloadAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/sales/{Uri.EscapeDataString(notrans)}/receipt-payload", ct: ct);
        if (!r.Success) return new ApiResult<ReceiptData>(false, null, r.Error);

        var rec = new ReceiptData { Notrans = notrans };
        int fieldNama = 0;
        if (TryGetProp(r.Data, "store", out var st) && st.ValueKind == JsonValueKind.Object)
        {
            rec.StoreName = TryGetString(st, "NAMA_PERUSAHAAN") ?? "SIMPOS";
            rec.StoreAddress = TryGetString(st, "ALAMAT") ?? string.Empty;
            rec.StorePhone = TryGetString(st, "TELP") ?? string.Empty;
            rec.Header1 = TryGetString(st, "FAKTUR_HEADER1") ?? string.Empty;
            rec.Header2 = TryGetString(st, "FAKTUR_HEADER2") ?? string.Empty;
            rec.Footer1 = TryGetString(st, "FAKTUR_FOOTER1") ?? rec.Footer1;
            rec.Footer2 = TryGetString(st, "FAKTUR_FOOTER2") ?? string.Empty;
            rec.Footer3 = TryGetString(st, "FAKTUR_FOOTER3") ?? string.Empty;
            fieldNama = TryGetInt(st, "FIELDNAMASTRUK", 0);
            rec.PromoVoucherKet1 = TryGetString(st, "PROMOVCR_KET1");
        }
        if (TryGetProp(r.Data, "transaction", out var tx) && tx.ValueKind == JsonValueKind.Object)
        {
            rec.Tanggal = (TryGetString(tx, "TGL_TRANS") ?? DateTime.Now.ToString("yyyy-MM-dd")).Split('T')[0];
            rec.Kasir = TryGetString(tx, "NAMA_KARYAWAN") ?? TryGetString(tx, "KODE_KARYAWAN") ?? "-";
            rec.Member = TryGetString(tx, "NAMA_PELANGGAN") ?? "Tunai";
            rec.CaraBayar = TryGetString(tx, "CARA_BAYAR") ?? "Tunai";
            rec.Potongan = TryGetDecimal(tx, "POTONGAN");
            rec.BiayaLain = TryGetDecimal(tx, "BIAYA_LAIN");
            rec.GrandTotal = TryGetDecimal(tx, "TOTAL_TRANS");
            rec.Dibayar = TryGetDecimal(tx, "DIBAYAR");
            rec.NilaiVoucher = TryGetDecimal(tx, "NILAI_VOUCHER");
            rec.NilaiPoin = TryGetDecimal(tx, "NILAI_POIN");
            rec.JenisKartu = TryGetString(tx, "JNS_KARTU");
            rec.NilaiKartu = TryGetDecimal(tx, "NILAI_KARTU");
            rec.AdminKartuNilai = TryGetDecimal(tx, "ADMIN_KARTU_NILAI");
            rec.NoRefBank = TryGetString(tx, "NO_REF_BANK");
            rec.TotalKredit = TryGetDecimal(tx, "TOTAL_KREDIT");
            rec.TglJatuhTempo = TryGetString(tx, "TGL_JTH_TEMPO")?.Split('T')[0];
            decimal paid = rec.Dibayar + rec.NilaiVoucher + rec.NilaiPoin + rec.NilaiKartu;
            rec.Kembalian = Math.Max(0m, paid - rec.GrandTotal);
        }
        if (TryGetProp(r.Data, "items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            decimal totalDisc = rec.Potongan;
            foreach (var it in itemsEl.EnumerateArray())
            {
                var nama = fieldNama == 1
                    ? (TryGetString(it, "ALIAS") ?? TryGetString(it, "NAMA_BARANG") ?? "-")
                    : (TryGetString(it, "NAMA_BARANG") ?? "-");
                decimal qty = TryGetDecimal(it, "QTY_JUAL", TryGetDecimal(it, "QTY", 1m));
                string sat = TryGetString(it, "SATUAN_JUAL") ?? TryGetString(it, "SATUAN") ?? "PCS";
                decimal hrg = TryGetDecimal(it, "HRG_JUAL2", TryGetDecimal(it, "HRG_JUAL"));
                decimal disc = TryGetDecimal(it, "DISKON");
                decimal sub = TryGetDecimal(it, "SUBTOTAL", qty * hrg - disc);
                totalDisc += disc;
                rec.Items.Add(new ReceiptLineItem(nama, qty, sat, hrg, disc, sub));
            }
            rec.Subtotal = rec.Items.Sum(x => x.Subtotal);
            rec.TotalHemat = totalDisc;
        }
        rec.TotalPoinMember = TryGetInt(r.Data, "totalPoinPelanggan", 0);
        rec.PpnPersen = TryGetDecimal(r.Data, "ppnPersen");
        rec.PpnNominal = TryGetDecimal(r.Data, "ppnNominal");
        rec.PembulatanNominal = TryGetDecimal(r.Data, "pembulatanNominal");
        rec.Header3 = TryGetString(r.Data, "headerStruk3") ?? string.Empty;
        rec.CetakLogoStruk = TryGetBool(r.Data, "cetakLogoStruk", false);
        rec.AutoCetakStruk = TryGetBool(r.Data, "autoCetakStruk", false);
        if (TryGetProp(r.Data, "promoVoucher", out var pv) && pv.ValueKind == JsonValueKind.Object)
        {
            rec.PromoVoucherKode = TryGetString(pv, "KODE_VOUCHER");
            rec.PromoVoucherNilai = TryGetDecimal(pv, "NILAI");
            rec.PromoVoucherAkhir = TryGetString(pv, "TGL_AKHIR")?.Split('T')[0];
        }
        return new ApiResult<ReceiptData>(true, rec);
    }

    public async Task<ApiResult<List<PendingSummaryDto>>> GetPendingListAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/pos/pending", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array)
            return new ApiResult<List<PendingSummaryDto>>(false, null, r.Error);

        var groups = new Dictionary<string, (string Kp, string Np, string Cb, int Cnt, decimal Tot)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in r.Data.EnumerateArray())
        {
            var no = TryGetString(row, "NOTRANS") ?? string.Empty;
            if (string.IsNullOrEmpty(no)) continue;
            var kp = TryGetString(row, "KODE_PELANGGAN") ?? "Tunai";
            var np = TryGetString(row, "NAMA_PELANGGAN") ?? "Tunai";
            var cb = TryGetString(row, "CARA_BAYAR") ?? "Tunai";
            decimal q = TryGetDecimal(row, "QTYJUAL", TryGetDecimal(row, "QTY", 1m));
            decimal h = TryGetDecimal(row, "HRGJUAL", TryGetDecimal(row, "HRG"));
            decimal disc = TryGetDecimal(row, "DISKON");
            groups.TryGetValue(no, out var cur);
            groups[no] = (kp, np, cb, cur.Cnt + 1, cur.Tot + Math.Max(0m, q * h - disc));
        }

        return new ApiResult<List<PendingSummaryDto>>(true,
            groups.Select(g => new PendingSummaryDto(g.Key, g.Value.Kp, g.Value.Np, g.Value.Cb, g.Value.Cnt, g.Value.Tot)).ToList());
    }

    public async Task<ApiResult<(string KodePelanggan, string NamaPelanggan, string CaraBayar, List<PendingLineDto> Items)>> GetPendingDetailAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/pending/{Uri.EscapeDataString(notrans)}", ct: ct);
        if (!r.Success) return new ApiResult<(string, string, string, List<PendingLineDto>)>(false, default, r.Error);

        var kp = TryGetString(r.Data, "kodePelanggan") ?? "Tunai";
        var np = TryGetString(r.Data, "namaPelanggan") ?? "Tunai";
        var cb = TryGetString(r.Data, "caraBayar") ?? "Tunai";
        var list = new List<PendingLineDto>();
        if (TryGetProp(r.Data, "items", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in arr.EnumerateArray())
            {
                list.Add(new PendingLineDto(
                    TryGetString(it, "KODE_BARANG") ?? string.Empty,
                    TryGetString(it, "NAMA_BARANG") ?? string.Empty,
                    TryGetDecimal(it, "QTYJUAL", TryGetDecimal(it, "QTY", 1m)),
                    TryGetString(it, "SATUANJUAL") ?? TryGetString(it, "SATUAN") ?? "PCS",
                    TryGetDecimal(it, "HRGJUAL", TryGetDecimal(it, "HRG")),
                    TryGetDecimal(it, "DISKON")));
            }
        }
        return new ApiResult<(string, string, string, List<PendingLineDto>)>(true, (kp, np, cb, list));
    }

    public async Task<ApiResult<string>> SavePendingAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/pending", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<bool>> DeletePendingAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Delete, $"api/pos/pending/{Uri.EscapeDataString(notrans)}", ct: ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<ActiveShiftInfo?>> GetActiveShiftAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/cash/deposits/active", ct: ct);
        if (!r.Success || r.Data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return new ApiResult<ActiveShiftInfo?>(r.Success, null, r.Error);

        var d = r.Data;
        return new ApiResult<ActiveShiftInfo?>(true, new ActiveShiftInfo
        {
            Notrans = TryGetString(d, "NOTRANS") ?? string.Empty,
            KodeKaryawan = TryGetString(d, "KODE_KARYAWAN") ?? string.Empty,
            SaldoAwal = TryGetDecimal(d, "SALDO_AWAL"),
            TglMasuk = (TryGetString(d, "TGL_MASUK") ?? "").Split('T')[0],
            JamMasuk = TryGetString(d, "JAM_MASUK") ?? ""
        });
    }

    public async Task<ApiResult<ActiveShiftInfo>> OpenShiftAsync(decimal saldoAwal, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/cash/deposits/open", new { saldoAwal }, ct);
        if (!r.Success) return new ApiResult<ActiveShiftInfo>(false, null, r.Error);
        return new ApiResult<ActiveShiftInfo>(true, new ActiveShiftInfo
        {
            Notrans = TryGetString(r.Data, "notrans") ?? string.Empty,
            SaldoAwal = saldoAwal,
            TglMasuk = DateTime.Now.ToString("yyyy-MM-dd"),
            JamMasuk = DateTime.Now.ToString("HH:mm:ss")
        });
    }

    public async Task<ApiResult<SetoranSummaryDto>> GetShiftSummaryAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/cash/deposits/{Uri.EscapeDataString(notrans)}/summary", ct: ct);
        if (!r.Success) return new ApiResult<SetoranSummaryDto>(false, null, r.Error);
        var d = r.Data;
        return new ApiResult<SetoranSummaryDto>(true, new SetoranSummaryDto(
            TryGetString(d, "notrans") ?? notrans,
            TryGetString(d, "kodeKaryawan") ?? string.Empty,
            TryGetDecimal(d, "saldoAwal"),
            TryGetDecimal(d, "totalTrans"),
            TryGetDecimal(d, "totalRetur"),
            TryGetDecimal(d, "totalPotongan"),
            TryGetDecimal(d, "totalBiaya"),
            TryGetDecimal(d, "totalKredit"),
            TryGetDecimal(d, "totalVoucher"),
            TryGetDecimal(d, "totalKartuKredit"),
            TryGetDecimal(d, "totalDebet"),
            TryGetDecimal(d, "totalPoin"),
            TryGetDecimal(d, "expectedTunai"),
            TryGetDecimal(d, "expectedDrawer")));
    }

    public async Task<ApiResult<decimal>> CloseShiftDepositAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/cash/deposits", payload, ct);
        return new ApiResult<decimal>(r.Success, r.Success ? TryGetDecimal(r.Data, "selisih") : 0m, r.Error);
    }

    public async Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchRecentSalesAsync(string? query, int limit = 30, CancellationToken ct = default) =>
        await SearchSalesByDateAsync(query, null, null, limit, ct);

    public async Task<ApiResult<List<(string Notrans, string Tanggal, string Pelanggan, decimal Total)>>> SearchSalesByDateAsync(string? query, DateTime? from, DateTime? to, int limit = 50, CancellationToken ct = default)
    {
        var qs = $"api/pos/sales?q={Uri.EscapeDataString(query ?? "")}&limit={limit}";
        if (from.HasValue) qs += $"&from={from.Value:yyyy-MM-dd}";
        if (to.HasValue) qs += $"&to={to.Value:yyyy-MM-dd}";
        var r = await SendAsync(HttpMethod.Get, qs, ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array)
            return new ApiResult<List<(string, string, string, decimal)>>(false, null, r.Error);
        var list = new List<(string, string, string, decimal)>();
        foreach (var s in r.Data.EnumerateArray())
        {
            list.Add((
                TryGetString(s, "NOTRANS") ?? "",
                (TryGetString(s, "TGL_TRANS") ?? "").Split('T')[0],
                TryGetString(s, "NAMA_PELANGGAN") ?? "Tunai",
                TryGetDecimal(s, "TOTAL_TRANS")));
        }
        return new ApiResult<List<(string, string, string, decimal)>>(true, list);
    }

    public async Task<ApiResult<List<ReturnableLineDto>>> GetReturnableItemsAsync(string notrans, CancellationToken ct = default)
    {
        var inv = await GetReturnableInvoiceAsync(notrans, ct);
        return new ApiResult<List<ReturnableLineDto>>(inv.Success, inv.Data?.Items, inv.Error);
    }

    public async Task<ApiResult<ReturnableInvoiceDto>> GetReturnableInvoiceAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/sales/{Uri.EscapeDataString(notrans.Trim())}/returnable", ct: ct);
        if (!r.Success) return new ApiResult<ReturnableInvoiceDto>(false, null, r.Error);
        var header = new ReturnableInvoiceHeaderDto(notrans.Trim(), "", "Tunai", "Tunai", 1);
        if (TryGetProp(r.Data, "header", out var h) && h.ValueKind == JsonValueKind.Object)
        {
            header = new ReturnableInvoiceHeaderDto(
                TryGetString(h, "NOTRANS") ?? notrans.Trim(),
                (TryGetString(h, "TGL_TRANS") ?? "").Split('T')[0],
                TryGetString(h, "NAMA_PELANGGAN") ?? "Tunai",
                TryGetString(h, "CARA_BAYAR") ?? "Tunai",
                TryGetInt(h, "STATUS_TERBAYAR", 1));
        }
        var list = new List<ReturnableLineDto>();
        if (TryGetProp(r.Data, "items", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in arr.EnumerateArray())
            {
                list.Add(new ReturnableLineDto(
                    TryGetString(it, "KODE_BARANG") ?? "",
                    TryGetString(it, "NAMA_BARANG") ?? "",
                    TryGetString(it, "SATUAN") ?? "PCS",
                    TryGetDecimal(it, "QTY_BELI"),
                    TryGetDecimal(it, "JML_RETUR"),
                    TryGetDecimal(it, "MAX_RETUR"),
                    TryGetDecimal(it, "HRG_JUAL")));
            }
        }
        return new ApiResult<ReturnableInvoiceDto>(true, new ReturnableInvoiceDto(header, list));
    }

    public async Task<ApiResult<string>> CreateSaleReturnAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/returns", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<bool>> SetCustomerExpiredAsync(string kodePelanggan, DateTime expiredDate, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/pos/customers/{Uri.EscapeDataString(kodePelanggan)}/set-expired", new { expiredDate }, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<bool>> AdjustCustomerPointsAsync(string kodePelanggan, int newPoin, string keterangan, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/pos/customers/{Uri.EscapeDataString(kodePelanggan)}/adjust-points", new { newPoin, keterangan }, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<string>> UpsertCustomerAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/master/customers", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? (TryGetString(r.Data, "kodePelanggan") ?? "OK") : null, r.Error);
    }

    public async Task<ApiResult<List<LoyaltyHistoryRow>>> GetCustomerLoyaltyHistoryAsync(string kodePelanggan, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/master/customers/{Uri.EscapeDataString(kodePelanggan)}/loyalty-history", ct: ct);
        if (!r.Success) return new ApiResult<List<LoyaltyHistoryRow>>(false, null, r.Error);
        var list = new List<LoyaltyHistoryRow>();
        var arr = r.Data.ValueKind == JsonValueKind.Array ? r.Data
            : (TryGetProp(r.Data, "entries", out var eEl) ? eEl
            : (TryGetProp(r.Data, "items", out var itEl) ? itEl
            : (TryGetProp(r.Data, "history", out var hEl) ? hEl : default)));
        if (arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in arr.EnumerateArray())
            {
                list.Add(new LoyaltyHistoryRow(
                    (TryGetString(row, "tanggal") ?? TryGetString(row, "TGL_PENUKARAN") ?? TryGetString(row, "TGL") ?? "").Split('T')[0],
                    TryGetString(row, "notrans") ?? TryGetString(row, "NOTRANS") ?? "",
                    TryGetString(row, "kategori") ?? TryGetString(row, "jenis") ?? TryGetString(row, "JENIS") ?? "Poin",
                    TryGetString(row, "keterangan") ?? "",
                    TryGetDecimal(row, "nilai", TryGetDecimal(row, "NILAI_POIN"))));
            }
        }
        return new ApiResult<List<LoyaltyHistoryRow>>(true, list);
    }

    public async Task<ApiResult<List<RewardItemDto>>> GetRewardItemsAsync(string type, string? query = null, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/rewards/items?type={Uri.EscapeDataString(type)}&q={Uri.EscapeDataString(query ?? "")}", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<RewardItemDto>>(false, null, r.Error);
        var list = new List<RewardItemDto>();
        foreach (var it in r.Data.EnumerateArray())
        {
            list.Add(new RewardItemDto(
                TryGetString(it, "KODE_BARANG") ?? "",
                TryGetString(it, "NAMA_BARANG") ?? "",
                TryGetString(it, "SATUAN") ?? "PCS",
                TryGetDecimal(it, "HRG_JUAL"),
                TryGetInt(it, "POIN_PENUKARAN", 0),
                TryGetDecimal(it, "STOK_AKHIR")));
        }
        return new ApiResult<List<RewardItemDto>>(true, list);
    }

    public async Task<ApiResult<string>> RedeemPointsForItemsAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/points/redeem", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<(string KodeVoucher, decimal Nilai, string TglAkhir, int SisaPoin)>> RedeemPointsForVoucherAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/points/redeem-voucher", payload, ct);
        if (!r.Success) return new ApiResult<(string, decimal, string, int)>(false, default, r.Error);
        return new ApiResult<(string, decimal, string, int)>(true, (
            TryGetString(r.Data, "kodeVoucher") ?? "",
            TryGetDecimal(r.Data, "nilai"),
            TryGetString(r.Data, "tglAkhir") ?? "",
            TryGetInt(r.Data, "sisaPoin", 0)));
    }

    public async Task<ApiResult<string>> GiveGiftAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/gifts", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<List<PettyCashRow>>> GetPettyCashAsync(string kelompok, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/cash/petty-cash/{Uri.EscapeDataString(kelompok)}", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<PettyCashRow>>(false, null, r.Error);
        var list = new List<PettyCashRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new PettyCashRow(
                (TryGetString(row, "TGL") ?? "").Split('T')[0],
                TryGetString(row, "NOTRANS") ?? "",
                TryGetString(row, "JENIS") ?? "",
                TryGetString(row, "KETERANGAN") ?? "",
                TryGetDecimal(row, "KAS_MASUK", TryGetDecimal(row, "kasMasuk")),
                TryGetDecimal(row, "KAS_KELUAR", TryGetDecimal(row, "kasKeluar")),
                TryGetDecimal(row, "SALDO", TryGetDecimal(row, "saldoBerjalan"))));
        }
        return new ApiResult<List<PettyCashRow>>(true, list);
    }

    public async Task<ApiResult<string>> AddPettyCashAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/cash/petty-cash", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<bool>> TransferCashAsync(string fromKelompok, string toKelompok, decimal nominal, string keterangan, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/cash/transfers?fromKelompok={Uri.EscapeDataString(fromKelompok)}&toKelompok={Uri.EscapeDataString(toKelompok)}&nominal={nominal.ToString(System.Globalization.CultureInfo.InvariantCulture)}&keterangan={Uri.EscapeDataString(keterangan ?? "")}", ct: ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<List<ReceivableRow>>> GetReceivablesAsync(string? customer = null, CancellationToken ct = default)
    {
        var qs = "api/pos/receivables?status=unpaid";
        if (!string.IsNullOrWhiteSpace(customer)) qs += $"&customer={Uri.EscapeDataString(customer)}";
        var r = await SendAsync(HttpMethod.Get, qs, ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<ReceivableRow>>(false, null, r.Error);
        var list = new List<ReceivableRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new ReceivableRow(
                TryGetString(row, "NOTRANS") ?? "",
                (TryGetString(row, "TGL_TRANS") ?? TryGetString(row, "TGLTRANS") ?? "").Split('T')[0],
                TryGetString(row, "KODE_PELANGGAN") ?? "",
                TryGetString(row, "NAMA_PELANGGAN") ?? "",
                TryGetDecimal(row, "TOTAL_TRANS", TryGetDecimal(row, "JML_PIUTANG")),
                TryGetDecimal(row, "JML_SALDO", TryGetDecimal(row, "SISA_PIUTANG", TryGetDecimal(row, "SISA"))),
                Math.Max(1, TryGetInt(row, "nextSetoranKe", TryGetInt(row, "NEXT_SETORAN_KE", 1))),
                (TryGetString(row, "nextDueDate") ?? TryGetString(row, "TGL_JATUH_TEMPO") ?? TryGetString(row, "TGL_JTH_TEMPO") ?? "").Split('T')[0],
                TryGetBool(row, "isOverdue", false),
                TryGetInt(row, "cicilanTerbayar", 0),
                TryGetInt(row, "jmlCicilan", TryGetInt(row, "JML_CICILAN", 0))));
        }
        return new ApiResult<List<ReceivableRow>>(true, list);
    }

    public async Task<ApiResult<bool>> PayReceivableAsync(string notrans, object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/pos/receivables/{Uri.EscapeDataString(notrans)}/pay", payload, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<bool>> BatchPayReceivablesAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/receivables/batch-pay", payload, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<List<BundleDto>>> GetBundlesAsync(string? query = null, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/bundles?q={Uri.EscapeDataString(query ?? "")}", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<BundleDto>>(false, null, r.Error);
        var list = new List<BundleDto>();
        foreach (var row in r.Data.EnumerateArray())
        {
            var comps = new List<BundleComponentDto>();
            if (TryGetProp(row, "components", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in arr.EnumerateArray())
                    comps.Add(new BundleComponentDto(TryGetString(c, "kodeBarang") ?? "", TryGetString(c, "namaBarang") ?? "", TryGetDecimal(c, "qty", 1m)));
            }
            list.Add(new BundleDto(
                TryGetString(row, "kodeBarang") ?? "",
                TryGetString(row, "namaBarang") ?? "",
                TryGetDecimal(row, "hargaJual"),
                comps));
        }
        return new ApiResult<List<BundleDto>>(true, list);
    }

    public async Task<ApiResult<string>> CreateInternalUsageAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/internal-usage", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<List<ServiceOrderRow>>> GetServiceOrdersAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/pos/service-orders", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<ServiceOrderRow>>(false, null, r.Error);
        var list = new List<ServiceOrderRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new ServiceOrderRow(
                TryGetString(row, "NOTRANS") ?? "",
                TryGetString(row, "KODE_SERVICE") ?? "",
                TryGetString(row, "NAMA_PELANGGAN") ?? "Tunai",
                TryGetString(row, "KETERANGAN") ?? "",
                TryGetString(row, "STATUS") ?? "Proses",
                TryGetDecimal(row, "JMLBAYAR"),
                TryGetInt(row, "STATUS_TERBAYAR", 1),
                (TryGetString(row, "TGL_TERIMA") ?? "").Split('T')[0],
                (TryGetString(row, "TGL_SELESAI") ?? "").Split('T')[0]));
        }
        return new ApiResult<List<ServiceOrderRow>>(true, list);
    }

    public async Task<ApiResult<List<ServiceCatalogRow>>> GetServiceCatalogAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/master/services", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<ServiceCatalogRow>>(false, null, r.Error);
        var list = new List<ServiceCatalogRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new ServiceCatalogRow(
                TryGetString(row, "KODE_SERVICE") ?? "",
                TryGetString(row, "NAMA_SERVICE") ?? "",
                TryGetDecimal(row, "BIAYA")));
        }
        return new ApiResult<List<ServiceCatalogRow>>(true, list);
    }

    public async Task<ApiResult<string>> CreateServiceOrderAsync(object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "api/pos/service-orders", payload, ct);
        return new ApiResult<string>(r.Success, r.Success ? TryGetString(r.Data, "notrans") : null, r.Error);
    }

    public async Task<ApiResult<bool>> UpdateServiceOrderAsync(string notrans, object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Put, $"api/pos/service-orders/{Uri.EscapeDataString(notrans)}", payload, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<List<ServiceInstallmentRow>>> GetServiceInstallmentsAsync(string notrans, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/pos/service-orders/{Uri.EscapeDataString(notrans)}/installments", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<ServiceInstallmentRow>>(false, null, r.Error);
        var list = new List<ServiceInstallmentRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new ServiceInstallmentRow(
                TryGetInt(row, "CICILANKE", 1),
                (TryGetString(row, "TGLSETOR") ?? "").Split('T')[0],
                TryGetDecimal(row, "JMLBAYAR"),
                TryGetInt(row, "TERBAYAR", 0),
                TryGetDecimal(row, "POTONGAN"),
                TryGetDecimal(row, "DENDA")));
        }
        return new ApiResult<List<ServiceInstallmentRow>>(true, list);
    }

    public async Task<ApiResult<bool>> PayServiceInstallmentAsync(string notrans, object payload, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"api/pos/service-orders/{Uri.EscapeDataString(notrans)}/pay", payload, ct);
        return new ApiResult<bool>(r.Success, r.Success, r.Error);
    }

    public async Task<ApiResult<List<VoucherListRow>>> GetVouchersAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/pos/vouchers/active", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<VoucherListRow>>(false, null, r.Error);
        var list = new List<VoucherListRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            list.Add(new VoucherListRow(
                TryGetString(row, "KODE_VOUCHER") ?? "",
                TryGetDecimal(row, "NILAI"),
                (TryGetString(row, "TGL_MULAI") ?? "").Split('T')[0],
                (TryGetString(row, "TGL_AKHIR") ?? "").Split('T')[0],
                TryGetInt(row, "JML", 0),
                TryGetInt(row, "PENUKARAN", 0),
                TryGetInt(row, "STATUS", 0)));
        }
        return new ApiResult<List<VoucherListRow>>(true, list);
    }

    public async Task<ApiResult<List<PromoSummaryRow>>> GetPromosSummaryAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/pos/promos/active", ct: ct);
        if (!r.Success) return new ApiResult<List<PromoSummaryRow>>(false, null, r.Error);
        var list = new List<PromoSummaryRow>();
        void ReadBucket(string prop, string kategori)
        {
            if (TryGetProp(r.Data, prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in arr.EnumerateArray())
                {
                    var kd = TryGetString(it, "KODE_PROMO") ?? TryGetString(it, "KODE_BARANG") ?? "-";
                    var det = TryGetString(it, "POTONGAN_PERSEN") is { Length: > 0 } p && p != "0" ? $"Diskon {p}%"
                        : TryGetDecimal(it, "POTONGAN_RP") > 0 ? $"Pot Rp {TryGetDecimal(it, "POTONGAN_RP"):N0}"
                        : TryGetDecimal(it, "HARGA_SATUAN") > 0 ? $"Harga Rp {TryGetDecimal(it, "HARGA_SATUAN"):N0}"
                        : TryGetString(it, "KODE_BARANG_BONUS") ?? (TryGetDecimal(it, "NOMINAL") > 0 ? $"Min Belanja Rp {TryGetDecimal(it, "NOMINAL"):N0}" : "Promo Aktif");
                    var per = $"{(TryGetString(it, "DARI_TGL") ?? "").Split('T')[0]} s/d {(TryGetString(it, "SAMPAI_TGL") ?? "").Split('T')[0]}";
                    list.Add(new PromoSummaryRow(kategori, kd, det, per));
                }
            }
        }
        ReadBucket("diskonJumlah", "Diskon Jumlah");
        ReadBucket("diskonPromo", "Promo Item");
        ReadBucket("diskonTotal", "Diskon Total");
        ReadBucket("barangBonus", "Barang Bonus");
        return new ApiResult<List<PromoSummaryRow>>(true, list);
    }

    public async Task<ApiResult<List<GudangStockRow>>> GetGudangStockByItemAsync(string kodeBarang, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"api/inventory/gudang-stock?q={Uri.EscapeDataString(kodeBarang)}&limit=100", ct: ct);
        if (!r.Success || r.Data.ValueKind != JsonValueKind.Array) return new ApiResult<List<GudangStockRow>>(false, null, r.Error);
        var list = new List<GudangStockRow>();
        foreach (var row in r.Data.EnumerateArray())
        {
            if ((TryGetString(row, "KODE_BARANG") ?? "").Equals(kodeBarang, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new GudangStockRow(TryGetString(row, "KODE_GUDANG") ?? "-", TryGetDecimal(row, "STOK_AKHIR")));
            }
        }
        return new ApiResult<List<GudangStockRow>>(true, list);
    }

    public Task<ApiResult<string>> GetItemImageUrl(string kodeBarang, CancellationToken ct = default) =>
        Task.FromResult(new ApiResult<string>(true, $"{_baseUrl}/api/master/items/{Uri.EscapeDataString(kodeBarang)}/image"));

    public async Task<ApiResult<string>> GetNextCustomerCodeAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "api/master/customers/next-code", ct: ct);
        if (!r.Success) return new ApiResult<string>(false, null, r.Error);
        var code = TryGetString(r.Data, "nextCode") ?? TryGetString(r.Data, "code") ?? "C0001";
        return new ApiResult<string>(true, code);
    }

    public Task<ApiResult<byte[]>> DownloadCompanyLogoAsync(CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Get, "api/admin/logo", ct: ct);

    public Task<ApiResult<bool>> SaveTerminalSettingsAsync(TerminalSettings settings, CancellationToken ct = default)
    {
        try
        {
            Config.TerminalSettingIniReader.SaveLocal(settings);
            SetBaseUrl(settings.ApiBaseUrl);
            return Task.FromResult(new ApiResult<bool>(true, true));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ApiResult<bool>(false, false, ex.Message));
        }
    }

    private async Task<ApiResult<byte[]>> DownloadBytesAsync(HttpMethod method, string relativeUrl, object? body = null, CancellationToken ct = default)
    {
        try
        {
            var fullUrl = $"{_baseUrl}/{relativeUrl.TrimStart('/')}";
            using var req = new HttpRequestMessage(method, fullUrl);
            var token = _bearerToken;
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var errTxt = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return new ApiResult<byte[]>(false, null, string.IsNullOrWhiteSpace(errTxt) ? $"HTTP {(int)resp.StatusCode}" : errTxt);
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return new ApiResult<byte[]>(true, bytes);
        }
        catch (Exception ex)
        {
            return new ApiResult<byte[]>(false, null, ex.Message);
        }
    }

    public Task<ApiResult<byte[]>> DownloadSalePdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Get, $"api/pos/sales/{Uri.EscapeDataString(notrans.Trim())}/pdf?paper={Uri.EscapeDataString(paper)}", ct: ct);

    public Task<ApiResult<byte[]>> DownloadDeliveryNotePdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Get, $"api/pos/sales/{Uri.EscapeDataString(notrans.Trim())}/delivery-note/pdf?paper={Uri.EscapeDataString(paper)}", ct: ct);

    public Task<ApiResult<byte[]>> DownloadReturnPdfAsync(string notrans, string paper = "a4", CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Get, $"api/pos/returns/{Uri.EscapeDataString(notrans.Trim())}/pdf?paper={Uri.EscapeDataString(paper)}", ct: ct);

    public Task<ApiResult<byte[]>> DownloadDepositPdfAsync(string notrans, CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Get, $"api/cash/deposits/{Uri.EscapeDataString(notrans.Trim())}/pdf", ct: ct);

    public Task<ApiResult<byte[]>> DownloadBarcodeLabelPdfAsync(object requestBody, CancellationToken ct = default) =>
        DownloadBytesAsync(HttpMethod.Post, "api/master/items/barcode-pdf", body: requestBody, ct: ct);

    private static bool TryGetProp(JsonElement el, string name, out JsonElement value)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            if (el.TryGetProperty(name, out value)) return true;
            foreach (var p in el.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement el, string name) =>
        TryGetProp(el, name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? (v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : v.ToString().Trim())
            : null;

    private static decimal TryGetDecimal(JsonElement el, string name, decimal fallback = 0m)
    {
        if (!TryGetProp(el, name, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out decimal d)) return d;
        if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal ds)) return ds;
        return fallback;
    }

    private static int TryGetInt(JsonElement el, string name, int fallback = 0)
    {
        if (!TryGetProp(el, name, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int isv)) return isv;
        return fallback;
    }

    private static bool TryGetBool(JsonElement el, string name, bool fallback)
    {
        if (!TryGetProp(el, name, out var v)) return fallback;
        if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32() != 0;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString()?.Trim();
            if (int.TryParse(s, out var iv)) return iv != 0;
            if (bool.TryParse(s, out var bv)) return bv;
        }
        return fallback;
    }

    private static bool TryGetBoolFlag(JsonElement el, string name, bool fallback) =>
        TryGetBool(el, name, fallback);
}
