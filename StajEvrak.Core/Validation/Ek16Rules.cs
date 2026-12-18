using System.Globalization;
using System.Text.RegularExpressions;

namespace StajEvrak.Core.Validation;

// 6.2 TC / Yabancı kimlik
public class NationalIdRule : ValidationRule
{
    public override string Name => "Kimlik No";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var id = (ctx.Data.NationalId ?? "").Trim();

        if (id.Length != 11 || !id.All(char.IsDigit))
        {
            yield return Error("Kimlik numarası 11 haneli olmalı ve yalnızca rakam içermeli.");
            yield break;
        }

        if (IsTurkish(ctx.Data.Nationality))
        {
            if (id[0] == '0')
            {
                yield return Error("T.C. kimlik numarası 0 ile başlayamaz.");
                yield break;
            }

            // T.C. kimlik algoritması: 10. ve 11. hane ilk hanelerden hesaplanır
            var d = id.Select(c => c - '0').ToArray();
            int d10 = ((d[0] + d[2] + d[4] + d[6] + d[8]) * 7 - (d[1] + d[3] + d[5] + d[7])) % 10;
            int d11 = d.Take(10).Sum() % 10;
            if (d[9] != d10 || d[10] != d11)
                yield return Error("T.C. kimlik numarası geçerli değil (algoritma kontrolü).");
        }
        else if (!id.StartsWith("99"))
        {
            yield return Error("Yabancı uyruklu öğrencinin kimlik numarası 99 ile başlamalı.");
        }
    }

    private static bool IsTurkish(string? nationality)
    {
        var key = new string((nationality ?? "").ToUpper(new CultureInfo("tr-TR")).Where(char.IsLetter).ToArray());
        return key is "TC" or "TÜRK" or "TÜRKİYE" or "TCVATANDAŞI";
    }
}

// 6.1 Telefon, e-posta (faks boş olabilir, kuralı yok)
public class ContactRule : ValidationRule
{
    private static readonly Regex PhonePattern = new(@"^\+90 \d{3} \d{3} \d{2} \d{2}$");
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    public override string Name => "İletişim";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var d = ctx.Data;

        if (string.IsNullOrWhiteSpace(d.Email) || string.IsNullOrWhiteSpace(d.Phone))
            yield return Error("Öğrencinin e-posta adresi ve telefonu birlikte bulunmalıdır.");

        if (!string.IsNullOrWhiteSpace(d.Phone) && !PhonePattern.IsMatch(d.Phone.Trim()))
            yield return Error($"Öğrenci telefonu '+90 xxx xxx xx xx' formatında olmalı (yazılan: {d.Phone}).");

        if (!string.IsNullOrWhiteSpace(d.CompanyPhone) && !PhonePattern.IsMatch(d.CompanyPhone.Trim()))
            yield return Error($"Firma telefonu '+90 xxx xxx xx xx' formatında olmalı (yazılan: {d.CompanyPhone}).");

        if (!string.IsNullOrWhiteSpace(d.Email) && !EmailPattern.IsMatch(d.Email.Trim()))
            yield return Error($"Öğrenci e-postası geçerli değil (yazılan: {d.Email}).");

        if (!string.IsNullOrWhiteSpace(d.CompanyEmail) && !EmailPattern.IsMatch(d.CompanyEmail.Trim()))
            yield return Error($"Firma e-postası geçerli değil (yazılan: {d.CompanyEmail}).");
    }
}

// 6.1 Adres: Mahalle, Cadde/Sokak, Bina No, Daire No, İlçe/İl sırasıyla ve tam
public class AddressRule : ValidationRule
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string Part, Regex Pattern)[] Parts =
    {
        ("Mahalle",     new Regex(@"\bMah(alle(si)?)?\b", Opt)),
        ("Cadde/Sokak", new Regex(@"\b(Cad(de(si)?)?|Cd|Sok(ak|ağı)?|Sk|Bulvar(ı)?|Blv)\b", Opt)),
        ("Bina No",     new Regex(@"\bNo\s*[:.]?\s*\d+", Opt)),
        ("Daire No",    new Regex(@"\b(Daire|D)\s*[:.]?\s*\d+", Opt)),
        ("İlçe/İl",     new Regex(@"\p{L}+\s*/\s*\p{L}+\s*$", Opt))
    };

    public override string Name => "Adres";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var address = (ctx.Data.Address ?? "").Trim();
        var missing = new List<string>();
        var outOfOrder = new List<string>();
        int position = 0;

        foreach (var (part, pattern) in Parts)
        {
            // Her parça bir öncekinden SONRA gelmeli
            var m = pattern.Match(address, position);
            if (m.Success)
                position = m.Index + m.Length;
            else if (pattern.IsMatch(address))
                outOfOrder.Add(part);
            else
                missing.Add(part);
        }

        if (missing.Any())
            yield return Error($"Adreste eksik bilgi var: {string.Join(", ", missing)}.");
        if (outOfOrder.Any())
            yield return Error($"Adres sırası yanlış ({string.Join(", ", outOfOrder)}). Doğru sıra: Mahalle, Cadde/Sokak, Bina No, Daire No, İlçe/İl.");
    }
}

// 6.3 Öğretim yılı tutarlılığı ve staj tarihlerinin döneme uyması
public class AcademicTermRule : ValidationRule
{
    public override string Name => "Öğretim Yılı";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var d = ctx.Data;
        var m = Regex.Match((d.AcademicTerm ?? "").Trim(), @"^(\d{4})\s*-\s*(\d{4})\s+(Güz|Bahar|Yaz)$",
                            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success)
        {
            yield return Error("Öğretim yılı '2025-2026 Bahar' biçiminde olmalı (Güz, Bahar veya Yaz).");
            yield break;
        }

        int y1 = int.Parse(m.Groups[1].Value), y2 = int.Parse(m.Groups[2].Value);
        if (y2 != y1 + 1)
        {
            yield return Error("Öğretim yılı ardışık iki yıl olmalı (örn. 2025-2026).");
            yield break;
        }

        var season = m.Groups[3].Value.ToLower(new CultureInfo("tr-TR"));
        var (from, to) = season switch
        {
            "güz" => (new DateTime(y1, 9, 1), new DateTime(y2, 1, 31)),
            "bahar" => (new DateTime(y2, 2, 1), new DateTime(y2, 6, 30)),
            _ => (new DateTime(y2, 7, 1), new DateTime(y2, 9, 30))
        };

        if (d.InternshipStart == null || d.InternshipEnd == null)
        {
            yield return Error("Staj başlangıç ve bitiş tarihleri girilmeli.");
            yield break;
        }
        if (d.InternshipEnd < d.InternshipStart)
            yield return Error("Staj bitiş tarihi başlangıç tarihinden önce olamaz.");
        if (d.InternshipStart < from || d.InternshipEnd > to)
            yield return Error($"Staj tarihleri {d.AcademicTerm} dönemi içinde olmalı ({from:dd.MM.yyyy} – {to:dd.MM.yyyy}).");
    }
}

// 6.3 Teslim tarihi: staj başlangıcından en az 30 gün önce
public class SubmissionDeadlineRule : ValidationRule
{
    public override string Name => "Teslim Tarihi";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var start = ctx.Data.InternshipStart;
        if (start == null) yield break;

        var deadline = start.Value.Date.AddDays(-30);
        var submitted = ctx.SubmittedAt.Date;

        if (submitted > deadline)
            yield return Error($"Belge staj başlangıcından en az 30 gün önce teslim edilmeli. " +
                               $"Son teslim tarihi {deadline:dd.MM.yyyy} idi. " +
                               $"Önerilen: staj başlangıcı en erken {submitted.AddDays(30):dd.MM.yyyy} olabilir.");
    }
}

// 6.3 Staj gün sayısı: seçilen günler, tarih aralığı, resmi tatiller
public class WorkDaysRule : ValidationRule
{
    public override string Name => "Staj Gün Sayısı";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var d = ctx.Data;
        var days = (d.SelectedWorkDays ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => (DayOfWeek)int.Parse(s))
            .ToHashSet();

        if (days.Count == 0)
        {
            yield return Error("Staj yapılacak haftalık günler seçilmedi.");
            yield break;
        }
        if (d.InternshipStart == null || d.InternshipEnd == null || d.InternshipEnd < d.InternshipStart)
            yield break;    // Tarih hatasını AcademicTermRule zaten bildiriyor

        int count = 0;
        var excluded = new List<string>();
        for (var t = d.InternshipStart.Value.Date; t <= d.InternshipEnd.Value.Date; t = t.AddDays(1))
        {
            if (!days.Contains(t.DayOfWeek)) continue;

            var holiday = TurkishHolidays.GetHolidayName(t);
            if (holiday != null)
            {
                excluded.Add($"{t:dd.MM.yyyy} ({holiday})");
                continue;
            }
            count++;
        }

        var holidayText = excluded.Any() ? $" Hesaptan çıkarılan resmi tatiller: {string.Join(", ", excluded)}." : "";

        if (d.WorkDaysCount != count)
            yield return Error($"Seçilen günlere göre staj {count} gün olmalı, belgede {d.WorkDaysCount} gün yazıyor.{holidayText}");
        else if (excluded.Any())
            yield return Warning($"Staj gün sayısı doğru.{holidayText}");
    }
}

// 6.5 Mühendis sayısı
public class EngineerCountRule : ValidationRule
{
    public override string Name => "Mühendis Sayısı";

    public override IEnumerable<ValidationIssue> Validate(RuleContext ctx)
    {
        var d = ctx.Data;

        if (d.EngineerCount == null || d.EngineerCount < 1)
            yield return Error("İşyerinde en az 1 mühendis bulunmalı.");
        else if (d.EngineerCount < 5 && string.IsNullOrWhiteSpace(d.EngineerDepartment))
            yield return Error("Mühendis sayısı 5'ten az. Mühendisin mezun olduğu bölüm belirtilmeli.");
        else if (d.EngineerCount < 5)
            yield return Warning($"Mühendis sayısı 5'ten az. Mühendisin bölümü: {d.EngineerDepartment}.");
    }
}