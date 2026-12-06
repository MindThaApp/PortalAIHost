using System.Globalization;

namespace PhotoFilter;

internal static class Csv
{
    public static string Field(string? value)
    {
        value ??= "";
        // A leading = + - @ would be run as a formula by a spreadsheet; paths and names can start with those.
        var needsGuard = value.Length > 0 && value[0] is '=' or '+' or '@';
        if (needsGuard)
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    public static string Row(params string?[] fields) => string.Join(',', fields.Select(Field));

    public static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
