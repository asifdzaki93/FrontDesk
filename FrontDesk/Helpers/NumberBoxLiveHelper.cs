using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FrontDesk.Helpers;

/// <summary>
/// Menghubungkan event TextChanged milik TextBox internal NumberBox WinUI 3
/// agar kalkulasi (mis. Kembalian Tunai) diperbarui secara live setiap kali user mengetik digit.
/// </summary>
public static class NumberBoxLiveHelper
{
    public static void AttachLiveTextChanged(NumberBox numberBox, Action<decimal> onLiveValue)
    {
        TextBox? hookedTextBox = null;

        void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox tb) return;
            onLiveValue(ParseLiveDecimal(tb.Text));
        }

        void TryHook()
        {
            if (hookedTextBox is not null) return;
            hookedTextBox = FindFirstChild<TextBox>(numberBox);
            if (hookedTextBox is not null)
                hookedTextBox.TextChanged += OnTextChanged;
        }

        numberBox.Loaded += (_, _) => TryHook();
        numberBox.Unloaded += (_, _) =>
        {
            if (hookedTextBox is not null)
            {
                hookedTextBox.TextChanged -= OnTextChanged;
                hookedTextBox = null;
            }
        };
    }

    public static decimal ParseLiveDecimal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return 0m;

        var s = raw.Trim()
            .Replace("Rp", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("rp", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" ", string.Empty);

        // Hanya sisakan digit, titik, dan koma
        var cleaned = new System.Text.StringBuilder(s.Length);
        foreach (char ch in s)
        {
            if (char.IsDigit(ch) || ch is '.' or ',')
                cleaned.Append(ch);
        }

        s = cleaned.ToString();
        if (s.Length == 0)
            return 0m;

        // Jika menggunakan format ribuan Indonesia (mis. "25.000" atau "100.000,50")
        if (s.Contains('.') && s.Contains(','))
        {
            s = s.Replace(".", string.Empty).Replace(',', '.');
        }
        else if (s.Contains('.'))
        {
            var parts = s.Split('.');
            bool looksLikeThousands = parts.Length > 2 || (parts.Length == 2 && parts[1].Length == 3);
            s = looksLikeThousands ? s.Replace(".", string.Empty) : s;
        }
        else if (s.Contains(','))
        {
            var parts = s.Split(',');
            bool looksLikeThousands = parts.Length > 2 || (parts.Length == 2 && parts[1].Length == 3);
            s = looksLikeThousands ? s.Replace(",", string.Empty) : s.Replace(',', '.');
        }

        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var val) && val >= 0m
            ? val
            : 0m;
    }

    private static T? FindFirstChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
                return typed;
            var nested = FindFirstChild<T>(child);
            if (nested is not null)
                return nested;
        }
        return null;
    }
}

