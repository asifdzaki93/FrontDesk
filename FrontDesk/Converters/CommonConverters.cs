using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace FrontDesk.Converters;

public sealed class BoolNegationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is bool b ? !b : false;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Visible;
}

public sealed class BoolToInverseVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Collapsed;
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        !string.IsNullOrWhiteSpace(value as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class CurrencyConverter : IValueConverter
{
    private static readonly CultureInfo IdCulture = CultureInfo.GetCultureInfo("id-ID");

    public static string FormatRupiah(decimal val) => $"Rp {val.ToString("N0", IdCulture)}";

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        decimal val = value switch
        {
            decimal d => d,
            double db => double.IsNaN(db) || double.IsInfinity(db) ? 0m : (decimal)db,
            int i => i,
            long l => l,
            _ => 0m
        };
        return FormatRupiah(val);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class DecimalToDoubleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value switch
        {
            decimal d => (double)d,
            int i => (double)i,
            long l => (double)l,
            double db => db,
            _ => 0.0
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is double db && !double.IsNaN(db) && !double.IsInfinity(db))
            return System.Convert.ToDecimal(db);
        return 0m;
    }
}

public sealed class IntToDoubleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is int i ? (double)i : 0.0;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is double db && !double.IsNaN(db) && !double.IsInfinity(db))
            return (int)Math.Round(db);
        return 0;
    }
}
