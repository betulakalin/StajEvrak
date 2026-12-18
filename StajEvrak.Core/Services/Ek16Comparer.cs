using System.Globalization;
using StajEvrak.Core.Entities;

namespace StajEvrak.Core.Services;

public record ComparisonItem(string Field, string? Expected, string? Actual, bool IsMatch);

public static class Ek16Comparer
{
    private static readonly CultureInfo Tr = new("tr-TR");

    // Taranmış belgede okunamayan alanlar böyle gösterilir (hata sayılmaz)
    public const string Unreadable = "(okunamadı)";

    // OCR okumasında bu orandan benzer metinler "aynı" kabul edilir (ör. "Arslan" ↔ "Arsian")
    private const double OcrTolerance = 0.80;

    // Form ↔ veri seti
    public static List<ComparisonItem> CompareWithRecord(Ek16Data form, StudentRecord record) => new()
    {
        Text("Ad Soyad", record.FullName, form.FullName),
        Text("Kimlik No", record.NationalId, form.NationalId),
        Text("Uyruk", record.Nationality, form.Nationality),
        Text("Öğrenci No", record.StudentNo, form.StudentNo),
        Date("Doğum Tarihi", record.BirthDate, form.BirthDate),
        Text("Bölüm", record.Department, form.Department),
        Text("E-posta", record.Email, form.Email),
        Text("Telefon", record.Phone, form.Phone),
        Text("Adres", record.Address, form.Address),
        Number("Önceki Staj Günü", record.PreviousInternshipDays, form.PreviousInternshipDays),
    };

    // Form ↔ belgeden okunan
    public static List<ComparisonItem> CompareWithDocument(Ek16Data form, Ek16Data doc)
    {
        if (doc.ReadByOcr)
            return CompareWithScannedDocument(form, doc);

        return new()
        {
            Text("Ad Soyad", doc.FullName, form.FullName),
            Text("Kimlik No", doc.NationalId, form.NationalId),
            Text("Uyruk", doc.Nationality, form.Nationality),
            Text("Öğrenci No", doc.StudentNo, form.StudentNo),
            Date("Doğum Tarihi", doc.BirthDate, form.BirthDate),
            Text("Bölüm", doc.Department, form.Department),
            Text("Öğretim Yılı", doc.AcademicTerm, form.AcademicTerm),
            Text("E-posta", doc.Email, form.Email),
            Text("Telefon", doc.Phone, form.Phone),
            Text("Adres", doc.Address, form.Address),
            Number("Önceki Staj Günü", doc.PreviousInternshipDays, form.PreviousInternshipDays),
            Text("Sağlık Statüsü", doc.HealthStatus, form.HealthStatus),
            Date("Staj Başlangıç", doc.InternshipStart, form.InternshipStart),
            Date("Staj Bitiş", doc.InternshipEnd, form.InternshipEnd),
            Number("Staj Gün Sayısı", doc.WorkDaysCount, form.WorkDaysCount),
            Text("Firma Adı", doc.CompanyName, form.CompanyName),
            Text("Firma Adresi", doc.CompanyAddress, form.CompanyAddress),
            Text("Firma Telefonu", doc.CompanyPhone, form.CompanyPhone),
            Text("Firma Faks", doc.CompanyFax, form.CompanyFax),
            Text("Firma E-posta", doc.CompanyEmail, form.CompanyEmail),
            Number("Mühendis Sayısı", doc.EngineerCount, form.EngineerCount),
        };
    }

    // Taranmış belge (OCR): yazılar birebir değil benzerlikle, telefonlar rakamlarıyla karşılaştırılır.
    // Okunamayan alan hata sayılmaz. Sağlık kutucuğu OCR ile güvenilir okunamadığı için atlanır.
    private static List<ComparisonItem> CompareWithScannedDocument(Ek16Data form, Ek16Data doc) => new()
    {
        Fuzzy("Ad Soyad", doc.FullName, form.FullName),
        Exact("Kimlik No", doc.NationalId, form.NationalId),
        Fuzzy("Uyruk", doc.Nationality, form.Nationality),
        Exact("Öğrenci No", doc.StudentNo, form.StudentNo),
        OcrDate("Doğum Tarihi", doc.BirthDate, form.BirthDate),
        Fuzzy("Bölüm", doc.Department, form.Department),
        Fuzzy("Öğretim Yılı", doc.AcademicTerm, form.AcademicTerm),
        Fuzzy("E-posta", doc.Email, form.Email),
        Phone("Telefon", doc.Phone, form.Phone),
        Fuzzy("Adres", doc.Address, form.Address),
        OcrNumber("Önceki Staj Günü", doc.PreviousInternshipDays, form.PreviousInternshipDays),
        OcrDate("Staj Başlangıç", doc.InternshipStart, form.InternshipStart),
        OcrDate("Staj Bitiş", doc.InternshipEnd, form.InternshipEnd),
        OcrNumber("Staj Gün Sayısı", doc.WorkDaysCount, form.WorkDaysCount),
        Fuzzy("Firma Adı", doc.CompanyName, form.CompanyName),
        Fuzzy("Firma Adresi", doc.CompanyAddress, form.CompanyAddress),
        Phone("Firma Telefonu", doc.CompanyPhone, form.CompanyPhone),
        Phone("Firma Faks", doc.CompanyFax, form.CompanyFax),
        Fuzzy("Firma E-posta", doc.CompanyEmail, form.CompanyEmail),
        OcrNumber("Mühendis Sayısı", doc.EngineerCount, form.EngineerCount),
    };

    private static string Normalize(string? s) =>
        new string((s ?? "").ToUpper(Tr).Where(char.IsLetterOrDigit).ToArray());

    private static ComparisonItem Text(string field, string? expected, string? actual) =>
        new(field, expected, actual, Normalize(expected) == Normalize(actual));

    private static ComparisonItem Date(string field, DateTime? expected, DateTime? actual) =>
        new(field, expected?.ToString("dd.MM.yyyy"), actual?.ToString("dd.MM.yyyy"),
            expected?.Date == actual?.Date);

    private static ComparisonItem Number(string field, int? expected, int? actual) =>
        new(field, expected?.ToString(), actual?.ToString(), expected == actual);

    // ---- OCR karşılaştırmaları: belgede okunamayan (null) alan "(okunamadı)" olarak geçer ----

    private static ComparisonItem Fuzzy(string field, string? scanned, string? form)
    {
        if (string.IsNullOrWhiteSpace(scanned))
            return new(field, Unreadable, form, true);

        // İki satıra bölünmüş hücrelerde OCR bazen sadece bir satırı okuyabiliyor:
        // okunan kısım formdakinin çok kısaysa "kısmen okundu" sayılır, hata değildir
        if (TextSimilarity.Fold(scanned).Length < TextSimilarity.Fold(form).Length * 0.6)
            return new(field, scanned + " (kısmen okundu)", form, true);

        return new(field, scanned, form, TextSimilarity.Similarity(scanned, form) >= OcrTolerance);
    }

    private static ComparisonItem Exact(string field, string? scanned, string? form) =>
        string.IsNullOrWhiteSpace(scanned)
            ? new(field, Unreadable, form, true)
            : Text(field, scanned, form);

    private static ComparisonItem OcrDate(string field, DateTime? scanned, DateTime? form) =>
        scanned == null ? new(field, Unreadable, form?.ToString("dd.MM.yyyy"), true) : Date(field, scanned, form);

    private static ComparisonItem OcrNumber(string field, int? scanned, int? form) =>
        scanned == null ? new(field, Unreadable, form?.ToString(), true) : Number(field, scanned, form);

    // Telefonlarda sadece son 10 rakam karşılaştırılır ("+90" OCR'da "*90" / "490" okunabiliyor)
    private static ComparisonItem Phone(string field, string? scanned, string? form)
    {
        if (string.IsNullOrWhiteSpace(scanned)) return new(field, Unreadable, form, true);
        return new(field, scanned, form, Last10Digits(scanned) == Last10Digits(form));
    }

    private static string Last10Digits(string? s)
    {
        var digits = new string((s ?? "").Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }
}
