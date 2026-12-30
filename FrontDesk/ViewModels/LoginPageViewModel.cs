using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Services;

namespace FrontDesk.ViewModels;

public partial class LoginPageViewModel : ObservableValidator
{
    private readonly IKasirApiClient _api;
    private readonly ISessionState _session;
    private readonly INavigationService _navigation;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "URL Server API wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(ApiBaseUrlError))]
    private string _apiBaseUrl;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "User ID Kasir wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(UsrIdError))]
    private string _usrId;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Password wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(PasswordError))]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    [ObservableProperty] private bool _isApiOnline;
    [ObservableProperty] private bool _isServerSettingsExpanded;
    [ObservableProperty] private string _apiStatusText = "Memeriksa koneksi API...";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool IsNotBusy => !IsBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string ApiBaseUrlError => GetFirstError(nameof(ApiBaseUrl));
    public string UsrIdError => GetFirstError(nameof(UsrId));
    public string PasswordError => GetFirstError(nameof(Password));

    public LoginPageViewModel(IKasirApiClient api, ISessionState session, INavigationService navigation)
    {
        _api = api;
        _session = session;
        _navigation = navigation;
        _apiBaseUrl = session.Terminal.ApiBaseUrl;
        _usrId = session.Terminal.LastUser;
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
    public async Task CheckHealthAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ApiBaseUrl))
        {
            IsApiOnline = false;
            IsServerSettingsExpanded = true;
            ApiStatusText = "URL Server API belum diatur.";
            return;
        }

        _api.SetBaseUrl(ApiBaseUrl);
        var res = await _api.CheckHealthAsync(ct);
        IsApiOnline = res.Success;
        ApiStatusText = res.Success ? "Server API Terhubung (Online)" : $"Server API Offline: {res.Error}";
        if (!IsApiOnline)
            IsServerSettingsExpanded = true;
    }

    [RelayCommand]
    public async Task LoginAsync(CancellationToken ct = default)
    {
        if (IsBusy) return;
        ErrorMessage = null;

        ValidateAllProperties();
        if (HasErrors)
        {
            ErrorMessage = GetErrors().Select(x => x.ErrorMessage).FirstOrDefault() ?? "Mohon lengkapi User ID dan Password.";
            return;
        }

        if (!Uri.TryCreate(ApiBaseUrl.Trim(), UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            IsServerSettingsExpanded = true;
            ErrorMessage = "Format Server API URL tidak valid (gunakan http:// atau https://).";
            return;
        }

        IsBusy = true;
        try
        {
            var normalizedUrl = ApiBaseUrl.Trim().TrimEnd('/');
            _api.SetBaseUrl(normalizedUrl);
            _session.Terminal.ApiBaseUrl = normalizedUrl;

            var loginRes = await _api.LoginAsync(UsrId.Trim(), Password, ct);
            if (!loginRes.Success || loginRes.Data is null)
            {
                ErrorMessage = loginRes.Error ?? "Login gagal. Periksa User ID dan Password.";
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

            _navigation.NavigateToPos();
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
