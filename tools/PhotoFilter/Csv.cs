using System.Globalization;

namespace PhotoFilter;

internal static class Csv
{
    public static string Field(string? value)
    {
        value ??= "";

        // A leading = + - @ tab or CR would be run as a formula by a spreadsheet; names can start with those.
        // Plain numbers (a score of -0.1) are left alone.
        if (value.Length > 0 && IsFormulaStart(value[0]) && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    public static string Row(params string?[] fields) => string.Join(',', fields.Select(Field));

    public static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static bool IsFormulaStart(char c) => c is '=' or '+' or '-' or '@' or '\t' or '\r';
}
