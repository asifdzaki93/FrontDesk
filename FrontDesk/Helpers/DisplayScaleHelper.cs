using FrontDesk.Core.Models;

namespace FrontDesk.Helpers;

public sealed record DisplayScaleMetrics(
    double HeroTotalFontSize,
    double CartTitleFontSize,
    double CartMetaFontSize,
    double CartNumberFontSize,
    double BarcodeFontSize,
    double PayButtonHeight,
    double RightPanelWidth);

/// <summary>
/// Mengatur metrik tipografi & dimensi kontrol berbasis jarak pandang kasir
/// (Standar 50cm, Berdiri 70-110cm [Default], Ekstra Besar >110cm) secara vektor tajam
/// melalui binding ViewModel tanpa memutasi ResourceDictionary XAML di saat konstruktor App.
/// </summary>
public static class DisplayScaleHelper
{
    public static PosDisplayScale CurrentScale { get; private set; } = PosDisplayScale.Berdiri;

    public static event Action<PosDisplayScale>? ScaleChanged;

    public static DisplayScaleMetrics GetMetrics(PosDisplayScale scale) => scale switch
    {
        PosDisplayScale.Standar => new DisplayScaleMetrics(
            HeroTotalFontSize: 42.0,
            CartTitleFontSize: 15.0,
            CartMetaFontSize: 12.5,
            CartNumberFontSize: 15.0,
            BarcodeFontSize: 16.0,
            PayButtonHeight: 54.0,
            RightPanelWidth: 380.0),

        PosDisplayScale.EkstraBesar => new DisplayScaleMetrics(
            HeroTotalFontSize: 58.0,
            CartTitleFontSize: 19.0,
            CartMetaFontSize: 14.5,
            CartNumberFontSize: 19.0,
            BarcodeFontSize: 20.0,
            PayButtonHeight: 68.0,
            RightPanelWidth: 428.0),

        _ => new DisplayScaleMetrics(
            HeroTotalFontSize: 52.0,
            CartTitleFontSize: 17.0,
            CartMetaFontSize: 13.5,
            CartNumberFontSize: 17.0,
            BarcodeFontSize: 18.0,
            PayButtonHeight: 62.0,
            RightPanelWidth: 404.0)
    };

    public static void SetInitialScale(PosDisplayScale scale)
    {
        CurrentScale = scale;
    }

    public static void ApplyScale(PosDisplayScale scale)
    {
        CurrentScale = scale;
        ScaleChanged?.Invoke(scale);
    }
}
