using System.Globalization;

namespace OnRecord.Domain.Knowledge;

/// <summary>
/// A calendar month: the precision career dates are usually known to. Written as <c>YYYY-MM</c>.
/// </summary>
public readonly record struct MonthYear : IComparable<MonthYear>
{
    public MonthYear(int year, int month)
    {
        if (year is < 1900 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, "Year must be between 1900 and 9999.");
        }

        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "Month must be between 1 and 12.");
        }

        Year = year;
        Month = month;
    }

    public int Year { get; }

    public int Month { get; }

    public static MonthYear Parse(string value) =>
        TryParse(value, out var result)
            ? result
            : throw new FormatException($"'{value}' is not a year and month in the form YYYY-MM.");

    public static bool TryParse(string? value, out MonthYear result)
    {
        result = default;
        var parts = value?.Trim().Split('-');
        if (parts is not [{ Length: 4 } yearText, { Length: 2 } monthText])
        {
            return false;
        }

        if (!int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || year < 1900
            || month is < 1 or > 12)
        {
            return false;
        }

        result = new MonthYear(year, month);
        return true;
    }

    public int CompareTo(MonthYear other) => (Year, Month).CompareTo((other.Year, other.Month));

    public static bool operator <(MonthYear left, MonthYear right) => left.CompareTo(right) < 0;

    public static bool operator >(MonthYear left, MonthYear right) => left.CompareTo(right) > 0;

    public static bool operator <=(MonthYear left, MonthYear right) => left.CompareTo(right) <= 0;

    public static bool operator >=(MonthYear left, MonthYear right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Year:D4}-{Month:D2}";
}
