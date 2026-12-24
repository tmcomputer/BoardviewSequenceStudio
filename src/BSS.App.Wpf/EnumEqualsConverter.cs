using System.Globalization;
using System.Windows.Data;

namespace BSS.App.Wpf;

/// <summary>Binds one radio button to one enum value, given as the converter parameter.</summary>
public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : Binding.DoNothing;
}
