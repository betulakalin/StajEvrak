using System.Globalization;
using StajEvrak.Core.Entities;

namespace StajEvrak.Core.Services;

// Ek-17 listesindeki bir öğrenci satırı. Hem Excel'e (Ek-17) hem Google Form'a aynı bilgiler gider:
// Ek-17 sütunları + öğrenci no + telefon + e-posta (forum duyurusu).
public record Ek17Row(
    string FirstName,
    string LastName,
    string IdAndNationality,
    string BirthDate,
    string HealthStatus,
    string InternshipStart,
    string InternshipEnd,
    string WorkDays,
    string AbsentDays,
    string Abroad,
    string Company,
    string StudentNo,
    string Phone,
    string Email)
{
    private static readonly CultureInfo Tr = new("tr-TR");

    public static Ek17Row From(Ek16Data f)
    {
        // "Ayşe Nur Demir" → Adı: "Ayşe Nur", Soyadı: "Demir"
        var parts = (f.FullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var first = parts.Length > 1 ? string.Join(" ", parts[..^1]) : string.Join(" ", parts);
        var last = parts.Length > 1 ? parts[^1] : "";

        return new Ek17Row(
            FirstName: first,
            LastName: last.ToUpper(Tr),                                   // Resmi listelerde soyadı büyük harf
            IdAndNationality: $"{f.NationalId} / {f.Nationality}",
            BirthDate: f.BirthDate?.ToString("dd.MM.yyyy") ?? "",
            HealthStatus: f.HealthStatus ?? "",                            // Ek-16'da işaretlenen rakam
            InternshipStart: f.InternshipStart?.ToString("dd.MM.yyyy") ?? "",
            InternshipEnd: f.InternshipEnd?.ToString("dd.MM.yyyy") ?? "",
            WorkDays: f.WorkDaysCount?.ToString() ?? "",
            AbsentDays: "-",                                               // Staj öncesi liste: henüz devamsızlık yok
            Abroad: "H",                                                   // Sistemde yurtdışı stajı alınmıyor
            Company: $"{f.CompanyName} - {f.CompanyAddress}",
            StudentNo: f.StudentNo ?? "",
            Phone: f.Phone ?? "",
            Email: f.Email ?? "");
    }

    // Google Form'daki soru sırasıyla aynı
    public string[] ToFormAnswers() => new[]
    {
        FirstName, LastName, IdAndNationality, BirthDate, HealthStatus, InternshipStart, InternshipEnd,
        WorkDays, AbsentDays, Abroad, Company, StudentNo, Phone, Email
    };

    public static readonly string[] FormQuestions =
    {
        "Adı", "Soyadı", "T.C. No / Uyruğu", "Doğum Tarihi", "Sağlık Yardım Statüsü",
        "Staj Başlangıç Tarihi", "Staj Bitiş Tarihi", "Staj Yaptığı Gün Sayısı", "Devam Etmediği Günler",
        "Yurtdışı Stajı mı? (E/H)", "İşletme Adı-Adresi", "Öğrenci Numarası", "Telefon Numarası", "E-posta"
    };
}
