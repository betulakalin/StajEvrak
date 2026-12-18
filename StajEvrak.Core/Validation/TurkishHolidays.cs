namespace StajEvrak.Core.Validation;

public static class TurkishHolidays
{
    // Her yıl aynı tarihte olan resmi tatiller
    private static readonly (int Month, int Day, string Name)[] FixedHolidays =
    {
        (1, 1, "Yılbaşı"),
        (4, 23, "Ulusal Egemenlik ve Çocuk Bayramı"),
        (5, 1, "Emek ve Dayanışma Günü"),
        (5, 19, "Atatürk'ü Anma, Gençlik ve Spor Bayramı"),
        (7, 15, "Demokrasi ve Milli Birlik Günü"),
        (8, 30, "Zafer Bayramı"),
        (10, 29, "Cumhuriyet Bayramı")
    };

    // Dini bayramlar her yıl kayar. Tarihleri Diyanet takviminden kontrol edin.
    private static readonly (DateTime Start, int Days, string Name)[] ReligiousHolidays =
    {
        (new DateTime(2026, 3, 20), 3, "Ramazan Bayramı"),
        (new DateTime(2026, 5, 27), 4, "Kurban Bayramı"),
        (new DateTime(2027, 3, 9), 3, "Ramazan Bayramı"),
        (new DateTime(2027, 5, 16), 4, "Kurban Bayramı"),
        (new DateTime(2028, 2, 26), 3, "Ramazan Bayramı"),
        (new DateTime(2028, 5, 4), 4, "Kurban Bayramı")
    };

    public static string? GetHolidayName(DateTime date)
    {
        var d = date.Date;
        foreach (var f in FixedHolidays)
            if (d.Month == f.Month && d.Day == f.Day) return f.Name;
        foreach (var r in ReligiousHolidays)
            if (d >= r.Start && d < r.Start.AddDays(r.Days)) return r.Name;
        return null;
    }
}