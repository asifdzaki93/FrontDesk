using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FrontDesk.Helpers;

/// <summary>
/// Utilitas aman untuk pemuatan aset gambar lokal (mode unpackaged tanpa ms-appx),
/// resolusi brush tema lintas ThemeDictionaries, dan fallback MicaBackdrop di Windows Server / PC Kasir.
/// </summary>
public static class ThemeResourceHelper
{
    public static BitmapImage? TryLoadLocalBitmap(params string[] relativeSegments)
    {
        try
        {
            var allSegments = new string[relativeSegments.Length + 1];
            allSegments[0] = AppContext.BaseDirectory;
            Array.Copy(relativeSegments, 0, allSegments, 1, relativeSegments.Length);

            var fullPath = Path.Combine(allSegments);
            if (!File.Exists(fullPath))
                return null;

            return new BitmapImage(new Uri(fullPath, UriKind.Absolute));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ThemeResourceHelper.TryLoadLocalBitmap", ex);
            return null;
        }
    }

    public static Brush? TryGetBrush(FrameworkElement? context, string key)
    {
        try
        {
            var appRes = Application.Current?.Resources;
            if (appRes is null)
                return null;

            var effectiveTheme = context is { ActualTheme: ElementTheme.Dark or ElementTheme.Light }
                ? context.ActualTheme
                : context?.RequestedTheme ?? ElementTheme.Default;

            var themeKey = effectiveTheme switch
            {
                ElementTheme.Dark => "Dark",
                ElementTheme.Light => "Light",
                _ => Application.Current?.RequestedTheme == ApplicationTheme.Dark ? "Dark" : "Light"
            };

            foreach (var merged in appRes.MergedDictionaries)
            {
                if (merged.ThemeDictionaries.TryGetValue(themeKey, out var themeObj) &&
                    themeObj is ResourceDictionary themeDict &&
                    themeDict.TryGetValue(key, out var val) &&
                    val is Brush themedBrush)
                {
                    return themedBrush;
                }

                if (merged.ThemeDictionaries.TryGetValue("Default", out var defaultObj) &&
                    defaultObj is ResourceDictionary defaultDict &&
                    defaultDict.TryGetValue(key, out var defVal) &&
                    defVal is Brush defBrush)
                {
                    return defBrush;
                }

                if (merged.TryGetValue(key, out var directMerged) && directMerged is Brush mergedBrush)
                {
                    return mergedBrush;
                }
            }

            if (appRes.TryGetValue(key, out var rootVal) && rootVal is Brush rootBrush)
                return rootBrush;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException($"ThemeResourceHelper.TryGetBrush({key})", ex);
        }

        return null;
    }

    public static void ApplyBackdropOrFallback(Window window, Panel rootPanel)
    {
        bool micaApplied = false;
        try
        {
            if (MicaController.IsSupported())
            {
                window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
                rootPanel.Background = new SolidColorBrush(Colors.Transparent);
                micaApplied = true;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ThemeResourceHelper.ApplyBackdropOrFallback", ex);
            micaApplied = false;
        }

        if (!micaApplied)
        {
            ApplySolidCanvasFallback(rootPanel);
            rootPanel.ActualThemeChanged += (_, _) => ApplySolidCanvasFallback(rootPanel);
        }
    }

    private static void ApplySolidCanvasFallback(Panel rootPanel)
    {
        var brush = TryGetBrush(rootPanel, "PageCanvasBrush");
        if (brush is not null)
        {
            rootPanel.Background = brush;
        }
        else
        {
            var isDark = rootPanel.ActualTheme == ElementTheme.Dark;
            rootPanel.Background = new SolidColorBrush(
                isDark
                    ? Windows.UI.Color.FromArgb(255, 24, 26, 32)
                    : Windows.UI.Color.FromArgb(255, 238, 241, 246));
        }
    }
}

