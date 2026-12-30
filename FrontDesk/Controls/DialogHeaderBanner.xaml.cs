using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FrontDesk.Controls;

public enum BannerTone
{
    Info,
    Success,
    Warning,
    Danger,
    Neutral
}

public sealed partial class DialogHeaderBanner : UserControl
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(DialogHeaderBanner), new PropertyMetadata("\uE946"));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(DialogHeaderBanner), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(DialogHeaderBanner), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ToneProperty =
        DependencyProperty.Register(nameof(Tone), typeof(BannerTone), typeof(DialogHeaderBanner), new PropertyMetadata(BannerTone.Info, OnToneChanged));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public BannerTone Tone
    {
        get => (BannerTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public DialogHeaderBanner()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyTone();
        ActualThemeChanged += (_, _) => ApplyTone();
    }

    private static void OnToneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DialogHeaderBanner banner)
            banner.ApplyTone();
    }

    private void ApplyTone()
    {
        var (bgKey, fgKey) = Tone switch
        {
            BannerTone.Success => ("StatusSuccessBgBrush", "StatusSuccessFgBrush"),
            BannerTone.Warning => ("StatusWarningBgBrush", "StatusWarningFgBrush"),
            BannerTone.Danger => ("StatusDangerBgBrush", "StatusDangerFgBrush"),
            BannerTone.Neutral => ("StatusNeutralBgBrush", "StatusNeutralFgBrush"),
            _ => ("StatusInfoBgBrush", "StatusInfoFgBrush")
        };

        if (Helpers.ThemeResourceHelper.TryGetBrush(this, bgKey) is { } bgBrush)
            IconBadge.Background = bgBrush;
        if (Helpers.ThemeResourceHelper.TryGetBrush(this, fgKey) is { } fgBrush)
            BannerIcon.Foreground = fgBrush;
    }
}

