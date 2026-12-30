using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Controls;

public sealed partial class TouchNumpadControl : UserControl
{
    public static readonly DependencyProperty TargetNumberBoxProperty =
        DependencyProperty.Register(
            nameof(TargetNumberBox),
            typeof(NumberBox),
            typeof(TouchNumpadControl),
            new PropertyMetadata(null, OnTargetChanged));

    public NumberBox? TargetNumberBox
    {
        get => (NumberBox?)GetValue(TargetNumberBoxProperty);
        set => SetValue(TargetNumberBoxProperty, value);
    }

    public event EventHandler? KeyCommitted;

    private string _buffer = string.Empty;

    public TouchNumpadControl()
    {
        InitializeComponent();
    }

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TouchNumpadControl ctrl)
            ctrl._buffer = string.Empty;
    }

    private void OnKeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string token } || TargetNumberBox is not { } nb || !nb.IsEnabled)
            return;

        if (token == "C")
        {
            _buffer = string.Empty;
            nb.Value = Math.Max(0, double.IsNaN(nb.Minimum) || double.IsInfinity(nb.Minimum) ? 0 : nb.Minimum);
        }
        else if (token == "BS")
        {
            if (string.IsNullOrEmpty(_buffer))
            {
                long cur = double.IsNaN(nb.Value) ? 0 : (long)Math.Max(0, nb.Value);
                _buffer = cur > 9 ? (cur / 10).ToString(CultureInfo.InvariantCulture) : string.Empty;
            }
            else
            {
                _buffer = _buffer[..^1];
            }
            double next = long.TryParse(_buffer, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
            nb.Value = ClampToNumberBox(nb, next);
        }
        else
        {
            if (string.IsNullOrEmpty(_buffer))
            {
                _buffer = token.TrimStart('0');
            }
            else if (_buffer.Length + token.Length <= 12)
            {
                _buffer += token;
            }

            double next = long.TryParse(_buffer, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
            nb.Value = ClampToNumberBox(nb, next);
        }

        KeyCommitted?.Invoke(this, EventArgs.Empty);
    }

    private static double ClampToNumberBox(NumberBox nb, double val)
    {
        if (!double.IsNaN(nb.Minimum) && !double.IsInfinity(nb.Minimum) && val < nb.Minimum)
            val = nb.Minimum;
        if (!double.IsNaN(nb.Maximum) && !double.IsInfinity(nb.Maximum) && val > nb.Maximum)
            val = nb.Maximum;
        return val;
    }
}

