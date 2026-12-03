using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace MaternityManagementSystem.Converters;

public sealed class PatientFullNameConverter : IMultiValueConverter
{
    public object Convert(
        object[] values,
        Type targetType,
        object parameter,
        CultureInfo culture)
    {
        return string.Join(
            " ",
            values
                .OfType<string>()
                .Select(name => name.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name)));
    }

    public object[] ConvertBack(
        object value,
        Type[] targetTypes,
        object parameter,
        CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
