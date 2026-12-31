using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Infrastructure.Api;
using FrontDesk.Services;

namespace FrontDesk.ViewModels;

public partial class LoginPageViewModel : ObservableValidator
{
    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly INavigationService _navigation;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Alamat Server API wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(ApiBaseUrlError))]
    private string _apiBaseUrl;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "ID Pengguna kasir wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(UsrIdError))]
    private string _usrId;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Kata sandi wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(PasswordError))]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    [ObservableProperty] private bool _isApiOnline;
    [ObservableProperty] private bool _isServerSettingsExpanded;
    [ObservableProperty] private bool _isScanningLan;
    [ObservableProperty] private string _apiStatusText = "Memeriksa koneksi API...";
    [ObservableProperty] private string? _connectionStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool IsNotBusy => !IsBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string ApiBaseUrlError => GetFirstError(nameof(ApiBaseUrl));
    public string UsrIdError => GetFirstError(nameof(UsrId));
    public string PasswordError => GetFirstError(nameof(Password));

    public Func<Task>? OnLoginSucceededAsync { get; set; }

    public LoginPageViewModel(IKasirApiClient api, ISessionState session, INavigationService navigation)
    {
        _api = api;
        _session = session;
        _navigation = navigation;
        _apiBaseUrl = session.Terminal.ApiBaseUrl;
        _usrId = string.IsNullOrWhiteSpace(session.Terminal.LastUser) ? "admin" : session.Terminal.LastUser;
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ApiBaseUrl)) OnPropertyChanged(nameof(ApiBaseUrlError));
            else if (e.PropertyName == nameof(UsrId)) OnPropertyChanged(nameof(UsrIdError));
            else if (e.PropertyName == nameof(Password)) OnPropertyChanged(nameof(PasswordError));
        };
    }

    private string GetFirstError(string propName) =>
        GetErrors(propName).Select(x => x.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? string.Empty;

    [RelayCommand]
    private void ToggleServerConfig()
    {
        IsServerSettingsExpanded = !IsServerSettingsExpanded;
    }

    [RelayCommand]
    public async Task CheckHealthAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ApiBaseUrl))
        {
            IsApiOnline = false;
            ApiStatusText = "URL Server API belum diatur.";
            ConnectionStatus = ApiStatusText;
            return;
        }

        var normalized = LanServerScanner.NormalizeBaseUrl(ApiBaseUrl);
        ApiBaseUrl = normalized;
        _api.SetBaseUrl(normalized);
        _session.Terminal.ApiBaseUrl = normalized;

        var discovered = await LanServerScanner.VerifyUrlAsync(normalized, ct);
        if (discovered is not null)
        {
            IsApiOnline = true;
            var ver = string.IsNullOrWhiteSpace(discovered.ApiVersion) ? "" : $" v{discovered.ApiVersion}";
            var tunnel = !string.IsNullOrWhiteSpace(discovered.TunnelPublicUrl)
                ? $"\nTunnel: {discovered.TunnelPublicUrl}"
                : "";
            ApiStatusText = $"Terhubung (Online{ver}) · {discovered.LatencyMs} ms";
            ConnectionStatus = $"{ApiStatusText}{tunnel}";
            return;
        }

        var res = await _api.CheckHealthAsync(ct);
        IsApiOnline = res.Success;
        ApiStatusText = res.Success ? "Server API Terhubung (Online)" : $"Server API Offline: {res.Error}";
        ConnectionStatus = ApiStatusText;
    }

    [RelayCommand]
    private async Task TestConnectionAsync(CancellationToken ct = default)
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = null;
        ConnectionStatus = "Menguji koneksi ke server...";
        try
        {
            await CheckHealthAsync(ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanLanAsync(CancellationToken ct = default)
    {
        if (IsBusy || IsScanningLan) return;
        IsScanningLan = true;
        ConnectionStatus = "Memindai server KasirApiService di jaringan LAN (port 5050)...";
        try
        {
            var found = await LanServerScanner.ScanLocalNetworkAsync(LanServerScanner.DefaultLanPort, ct: ct);
            if (found.Count > 0)
            {
                ApiBaseUrl = found[0].Url;
                _api.SetBaseUrl(ApiBaseUrl);
                _session.Terminal.ApiBaseUrl = ApiBaseUrl;
                IsApiOnline = true;
                var tunnelInfo = !string.IsNullOrWhiteSpace(found[0].TunnelPublicUrl)
                    ? $" · Tunnel: {found[0].TunnelPublicUrl}"
                    : "";
                ConnectionStatus = $"Ditemukan {found.Count} server — dipilih {found[0].Url} ({found[0].LatencyMs} ms){tunnelInfo}";
                ApiStatusText = "Server API Terhubung (Online)";
            }
            else
            {
                IsApiOnline = false;
                ConnectionStatus = "Tidak ditemukan server KasirApiService pada port 5050 di jaringan LAN.";
            }
        }
        catch (Exception ex)
        {
            IsApiOnline = false;
            ConnectionStatus = $"Gagal memindai LAN: {ex.Message}";
        }
        finally
        {
            IsScanningLan = false;
        }
    }

    [RelayCommand]
    public async Task LoginAsync(CancellationToken ct = default)
    {
        if (IsBusy) return;
        ErrorMessage = null;

        ValidateAllProperties();
        if (HasErrors)
        {
            ErrorMessage = GetErrors().Select(x => x.ErrorMessage).FirstOrDefault() ?? "ID pengguna dan kata sandi wajib diisi.";
            return;
        }

        var normalizedUrl = LanServerScanner.NormalizeBaseUrl(ApiBaseUrl);
        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            IsServerSettingsExpanded = true;
            ErrorMessage = "Format Alamat Server tidak valid (gunakan http:// atau https://).";
            return;
        }

        IsBusy = true;
        try
        {
            ApiBaseUrl = normalizedUrl;
            _api.SetBaseUrl(normalizedUrl);
            _session.Terminal.ApiBaseUrl = normalizedUrl;

            var loginRes = await _api.LoginAsync(UsrId.Trim(), Password, ct);
            if (!loginRes.Success || loginRes.Data is null)
            {
                ErrorMessage = loginRes.Error ?? "Login gagal. Periksa ID pengguna dan kata sandi.";
                return;
            }

            _session.CurrentUser = loginRes.Data;
            _session.Terminal.LastUser = loginRes.Data.UsrId;
            await _api.SaveTerminalSettingsAsync(_session.Terminal, ct);

            var settingsRes = await _api.GetStoreSettingsAsync(ct);
            if (settingsRes.Success && settingsRes.Data is not null)
                _session.StoreSettings = settingsRes.Data;

            var shiftRes = await _api.GetActiveShiftAsync(ct);
            if (shiftRes.Success)
                _session.ActiveShift = shiftRes.Data;

            Password = string.Empty;
            if (OnLoginSucceededAsync is not null)
            {
                await OnLoginSucceededAsync();
            }
            else
            {
                _navigation.NavigateToPos();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Gagal login: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleTheme() => _navigation.ToggleTheme();

    [RelayCommand]
    private void OpenTouchKeyboard() => _navigation.LaunchTouchKeyboard();
}
