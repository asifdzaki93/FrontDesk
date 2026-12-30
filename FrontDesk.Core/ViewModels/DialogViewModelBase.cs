using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FrontDesk.Core.ViewModels;

/// <summary>
/// Base ViewModel untuk seluruh form & dialog dengan dukungan validasi hybrid
/// (INotifyDataErrorInfo per-field + ErrorMessage untuk InfoBar) serta guard anti-double-submit.
/// </summary>
public abstract partial class DialogViewModelBase : ObservableValidator, IDisposable
{
    private readonly SemaphoreSlim _submitGate = new(1, 1);
    private CancellationTokenSource _cts = new();
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInfo))]
    private string? _infoMessage;

    public bool IsNotBusy => !IsBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasInfo => !string.IsNullOrWhiteSpace(InfoMessage);

    protected CancellationToken DialogToken => _cts.Token;

    protected DialogViewModelBase()
    {
        ErrorsChanged += OnValidationErrorsChanged;
    }

    protected virtual void OnValidationErrorsChanged(object? sender, DataErrorsChangedEventArgs e)
    {
        OnPropertyChanged(nameof(FirstValidationError));
    }

    public string? FirstValidationError =>
        GetErrors().Select(x => x.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));

    public string GetFieldError(string propertyName) =>
        string.Join(" ", GetErrors(propertyName).Select(x => x.ErrorMessage).Where(m => !string.IsNullOrWhiteSpace(m)));

    public bool ValidateForm()
    {
        ClearMessages();
        ValidateAllProperties();
        if (HasErrors)
        {
            ErrorMessage = FirstValidationError ?? "Mohon periksa kembali isian form yang belum valid.";
            return false;
        }
        return true;
    }

    public void ClearMessages()
    {
        ErrorMessage = null;
        InfoMessage = null;
    }

    /// <summary>
    /// Menjalankan aksi async dengan SemaphoreSlim(1,1) agar klik ganda / tekan F12 beruntun tidak memicu double-submit.
    /// </summary>
    protected async Task<bool> ExecuteGuardedAsync(Func<CancellationToken, Task<bool>> action)
    {
        if (!await _submitGate.WaitAsync(0).ConfigureAwait(true))
            return false;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            return await action(DialogToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (DialogToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            _submitGate.Release();
        }
    }

    public void CancelPendingOperations()
    {
        if (_disposed) return;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException) { }
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ErrorsChanged -= OnValidationErrorsChanged;
        try
        {
            _cts.Cancel();
            _cts.Dispose();
        }
        catch (ObjectDisposedException) { }
        _submitGate.Dispose();
        GC.SuppressFinalize(this);
    }
}

