using System.Diagnostics;
using System.Text.Json;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;

namespace FrontDesk.Infrastructure.State;

/// <summary>
/// Penyimpanan lokal atomik untuk penanda sesi aktif (deteksi crash / mati lampu)
/// dan auto-save draft keranjang per user kasir di %LocalAppData%\SimposFrontDesk.
/// </summary>
public sealed class LocalSessionRecoveryService : ISessionRecoveryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _baseDir;
    private readonly object _syncLock = new();

    public LocalSessionRecoveryService(string? baseDirectoryOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(baseDirectoryOverride))
        {
            _baseDir = baseDirectoryOverride;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _baseDir = !string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(localAppData, "SimposFrontDesk")
                : AppContext.BaseDirectory;
        }
    }

    private string SessionMarkerPath => Path.Combine(_baseDir, "session_state.json");

    private string GetDraftPath(string usrId)
    {
        var safe = SanitizeKey(usrId);
        return Path.Combine(_baseDir, $"cart_draft_{safe}.json");
    }

    private static string SanitizeKey(string? usrId)
    {
        if (string.IsNullOrWhiteSpace(usrId))
            return "default";

        var invalid = Path.GetInvalidFileNameChars();
        var chars = usrId.Trim().ToLowerInvariant()
            .Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c)
            .ToArray();
        return chars.Length == 0 ? "default" : new string(chars);
    }

    public void MarkSessionStarted(string usrId, string? activeShiftNotrans)
    {
        var marker = new SessionRunMarker
        {
            IsRunning = true,
            UsrId = usrId?.Trim(),
            ActiveShiftNotrans = string.IsNullOrWhiteSpace(activeShiftNotrans) ? null : activeShiftNotrans.Trim(),
            UpdatedAt = DateTimeOffset.Now
        };
        WriteJsonAtomic(SessionMarkerPath, marker);
    }

    public void UpdateActiveShift(string usrId, string? activeShiftNotrans)
    {
        var marker = new SessionRunMarker
        {
            IsRunning = true,
            UsrId = usrId?.Trim(),
            ActiveShiftNotrans = string.IsNullOrWhiteSpace(activeShiftNotrans) ? null : activeShiftNotrans.Trim(),
            UpdatedAt = DateTimeOffset.Now
        };
        WriteJsonAtomic(SessionMarkerPath, marker);
    }

    public void MarkSessionCleanExit()
    {
        var marker = ReadJson<SessionRunMarker>(SessionMarkerPath) ?? new SessionRunMarker();
        marker.IsRunning = false;
        marker.UpdatedAt = DateTimeOffset.Now;
        WriteJsonAtomic(SessionMarkerPath, marker);
    }

    public bool WasLastSessionAbrupt(string usrId, out SessionRunMarker? marker)
    {
        marker = ReadJson<SessionRunMarker>(SessionMarkerPath);
        if (marker is null || !marker.IsRunning)
            return false;

        if (!string.IsNullOrWhiteSpace(marker.UsrId) &&
            !string.IsNullOrWhiteSpace(usrId) &&
            !string.Equals(marker.UsrId.Trim(), usrId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public void SaveCartDraft(CartDraftSnapshot draft)
    {
        if (draft is null || draft.Items.Count == 0)
        {
            ClearCartDraft(draft?.UsrId ?? string.Empty);
            return;
        }

        draft.SavedAt = DateTimeOffset.Now;
        WriteJsonAtomic(GetDraftPath(draft.UsrId), draft);
    }

    public CartDraftSnapshot? LoadCartDraft(string usrId)
    {
        var draft = ReadJson<CartDraftSnapshot>(GetDraftPath(usrId));
        return draft is { Items.Count: > 0 } ? draft : null;
    }

    public void ClearCartDraft(string usrId)
    {
        try
        {
            lock (_syncLock)
            {
                var path = GetDraftPath(usrId);
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LocalSessionRecoveryService] ClearCartDraft failed: {ex.Message}");
        }
    }

    private void WriteJsonAtomic<T>(string path, T payload)
    {
        try
        {
            lock (_syncLock)
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
                var json = JsonSerializer.Serialize(payload, JsonOptions);
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LocalSessionRecoveryService] WriteJsonAtomic failed ({path}): {ex.Message}");
        }
    }

    private T? ReadJson<T>(string path) where T : class
    {
        try
        {
            lock (_syncLock)
            {
                if (!File.Exists(path))
                    return null;
                var json = File.ReadAllText(path);
                return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, JsonOptions);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LocalSessionRecoveryService] ReadJson failed ({path}): {ex.Message}");
            return null;
        }
    }
}

