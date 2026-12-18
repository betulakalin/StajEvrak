using System.Globalization;
using System.Text.RegularExpressions;
using StajEvrak.Core.Entities;
using StajEvrak.Core.Interfaces;
using StajEvrak.Core.Services;

namespace StajEvrak.Infrastructure.Readers;

// Word, PDF ve görüntü okuyucularının ortak kısmı: etiketlerden değerleri alıp Ek16Data'ya çevirmek
public abstract class Ek16ReaderBase : IEk16Reader
{
    private static readonly CultureInfo Tr = new("tr-TR");
    private static readonly string[] DateFormats =
        { "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" };

    // Alt sınıf belgeyi OCR ile okuduysa true yapar → OCR'a özgü düzeltmeler uygulanır
    protected bool UsedOcr { get; set; }

    // Madde 4.5 için: alt sınıflar ReadFields sırasında doldurur (bulamazsa null bırakır)
    protected Func<string, string?>? Employer { get; set; }     // İşveren/yetkili bölümündeki değerler
    protected bool? StampFound { get; set; }                     // İşveren bölümünde imza/kaşe var mı
    protected bool? ApprovalsEmpty { get; set; }                 // Öğrenci/danışman onay kutuları boş mu

    // Onay kutularında matbu olarak basılı olan yazılar; bunlar dışında bir şey varsa kutu doldurulmuş demektir
    private static readonly string[] ApprovalTemplate =
    {
        "Belge üzerindeki bilgilerin doğru olduğunu bildirir, staj yapacağım firmanın iş yeri kurallarına uyacağımı, " +
        "öğrencilik sıfatına yakışmayan hiçbir eylem ve fiilde bulunmayacağıma, üniversitem ve fakültem adına " +
        "iyi bir çalışma sergileyeceğimi arz ederim",
        "Tarih", "İmza", "Soyadı", "Adı"
    };

    public abstract bool CanRead(string extension);

    // Alt sınıflar sadece şunu bilir: "etiketi ver, yanındaki değeri bul"
    protected abstract (Func<string, string?> Student, Func<string, string?> Company) ReadFields(Stream stream);

    public Ek16Data Read(Stream stream)
    {
        UsedOcr = false;
        Employer = null;
        StampFound = null;
        ApprovalsEmpty = null;
        var (s, c) = ReadFields(stream);

        // "10000000146 / T.C." → kimlik no + uyruk
        var idAndNationality = s("T.C. KİMLİK NO") ?? "";
        var nationalId = Regex.Match(idAndNationality, @"\d{11}");
        var nationality = Regex.Replace(idAndNationality, @"\d{11}", "").Trim(' ', '/', '-');

        // "ali@ornek.com / +90 532 111 22 33" → e-posta + telefon
        var emailAndPhone = s("E-POSTA") ?? "";
        var email = Regex.Match(emailAndPhone, @"[\w.+-]+@[\w-]+(\.[\w-]+)+");
        var phone = (email.Success ? emailAndPhone.Replace(email.Value, "") : emailAndPhone).Trim(' ', '/', ',', ';');

        // Sağlık statüsü: işaretli kutucuk "2-☒" gibi görünür (elle "2- X" yazılmış da olabilir)
        var health = Regex.Match(s("SAĞLIK YARDIM") ?? "", @"(\d)\s*-\s*[☒Xx✓✔]");

        var data = new Ek16Data
        {
            Source = DataSource.Extracted,

            NationalId = nationalId.Success ? nationalId.Value : null,
            Nationality = nationality.Length > 0 ? nationality : null,
            FullName = s("ADI SOYADI"),
            BirthDate = ParseDate(s("DOĞUM TARİHİ")),
            StudentNo = s("ÖĞRENCİ NUMARASI"),
            Address = s("İKAMETG"),
            Department = s("BÖLÜMÜ"),
            PreviousInternshipDays = ParseInt(s("DAHA ÖNCE YAPTIĞI STAJ")),
            AcademicTerm = s("ÖĞRETİM YILI"),
            Email = email.Success ? email.Value : null,
            Phone = phone.Length > 0 ? phone : null,
            HealthStatus = health.Success ? health.Groups[1].Value : null,

            CompanyName = c("ADI"),
            CompanyPhone = c("TELEFON NO"),
            CompanyFax = c("FAX NO"),
            CompanyEmail = c("E-POSTA ADRESİ")?.Replace(" ", ""),   // Dar hücrede satıra bölünmüş olabilir
            EngineerCount = ParseInt(c("MÜHENDİS SAYISI")),
            CompanyAddress = c("ADRES BİLGİSİ"),
            InternshipStart = ParseDate(c("STAJ BAŞLAMA TARİHİ")),
            InternshipEnd = ParseDate(c("STAJ BİTİŞ TARİHİ")),
            WorkDaysCount = ParseInt(c("STAJ GÜN SAYISI"))
        };

        data.EmployerName = Employer?.Invoke("ADI SOYADI");
        data.EmployerTitle = Employer?.Invoke("GÖREV");
        data.EmployerEmail = Employer?.Invoke("E-POSTA");
        data.EmployerPhone = Employer?.Invoke("TELEFON");
        data.HasStamp = StampFound;
        data.ApprovalsEmpty = ApprovalsEmpty;

        if (UsedOcr) FixOcrReading(data, s, c);
        return data;
    }

    // OCR'ın tipik hatalarını düzeltir
    private static void FixOcrReading(Ek16Data d, Func<string, string?> s, Func<string, string?> c)
    {
        d.ReadByOcr = true;

        // '@' işareti OCR'da "©" veya "(d" olarak okunabiliyor; e-posta ile telefonu kendimiz ayırıyoruz
        var raw = FixAtSign(s("E-POSTA"));
        if (raw != null)
        {
            var emailPart = raw;
            var phonePart = Regex.Match(raw, @"[^\s\d/]?\d[\d\s]*$");   // Sondaki rakam grubu = telefon
            if (phonePart.Success && Digits(phonePart.Value).Length >= 10)
            {
                d.Phone = FormatPhone(phonePart.Value);
                emailPart = raw[..phonePart.Index];
            }
            emailPart = CutEmail(emailPart.Replace(" ", "").Trim('/', ',', ';'));
            d.Email = emailPart.Length > 0 ? emailPart : null;
        }

        var companyEmail = FixAtSign(c("E-POSTA ADRESİ"))?.Replace(" ", "");
        d.CompanyEmail = companyEmail == null ? null : CutEmail(companyEmail);
        d.CompanyPhone = FormatPhone(c("TELEFON NO"));
        d.CompanyFax = FormatPhone(c("FAX NO"));

        // Kutucuk işaretleri OCR ile güvenilir okunamıyor
        d.HealthStatus = null;

        // Rakamı yanlış okunmuş kimlik no (kontrol hanesi tutmuyor) karşılaştırılmasın → "okunamadı"
        if (d.NationalId != null && !d.NationalId.StartsWith("99") && !IsValidTcNo(d.NationalId))
            d.NationalId = null;

        // "T.C." gibi kısa yazılar OCR'da bozuk okunabiliyor ("BG.", "17 iLe"):
        // uyruk kısa okunduysa ve kimlik no geçerli bir T.C. numarasıysa "T.C." kabul et, değilse okunamadı say
        bool foreign = d.NationalId?.StartsWith("99") ?? false;
        if (!foreign && TextSimilarity.Fold(d.Nationality).Length <= 5)
            d.Nationality = d.NationalId != null ? "T.C." : null;
    }

    // T.C. kimlik no algoritması: 10. hane = ((tekler*7) - çiftler) mod 10, 11. hane = ilk 10 hanenin toplamı mod 10
    private static bool IsValidTcNo(string id)
    {
        if (id.Length != 11 || id[0] == '0' || !id.All(char.IsDigit)) return false;
        var n = id.Select(ch => ch - '0').ToArray();
        int odd = n[0] + n[2] + n[4] + n[6] + n[8];
        int even = n[1] + n[3] + n[5] + n[7];
        int d10 = ((odd * 7 - even) % 10 + 10) % 10;
        int d11 = n.Take(10).Sum() % 10;
        return n[9] == d10 && n[10] == d11;
    }

    // E-postanın ".com", ".com.tr" gibi uzantısından sonrasını atar (yan hücreden taşan yazılar)
    private static string CutEmail(string s)
    {
        var m = Regex.Match(s, @"^.*?\.(com|net|org|edu|gov|info|biz)(\.tr)?", RegexOptions.IgnoreCase);
        return m.Success ? m.Value : s;
    }

    private static string? FixAtSign(string? s) =>
        s == null ? null : Regex.Replace(s, @"©|®|\([da@]", "@");

    private static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    // Rakamların son 10 hanesinden "+90 xxx xxx xx xx" üretir ("*90", "490" gibi okuma hatalarını düzeltir)
    private static string? FormatPhone(string? s)
    {
        var d = Digits(s);
        if (d.Length < 10) return null;
        d = d[^10..];
        return $"+90 {d[..3]} {d[3..6]} {d[6..8]} {d[8..]}";
    }

    // Onay kutusunun yazısından matbu kısımlar çıkarılınca geriye bir şey kalmıyorsa kutu boştur
    protected static bool IsApprovalTextEmpty(string text)
    {
        var rest = TextSimilarity.Fold(text);
        foreach (var t in ApprovalTemplate)
            rest = rest.Replace(TextSimilarity.Fold(t), "");
        return rest.Length == 0;
    }

    // Büyük/küçük harf, boşluk ve noktalama farkını yok sayar
    protected static string Normalize(string? s) =>
        new string((s ?? "").ToUpper(Tr).Where(char.IsLetterOrDigit).ToArray());

    private static DateTime? ParseDate(string? s)
    {
        // OCR tarihin yanına fazladan karakter ekleyebilir: içindeki ilk tarih kalıbını al
        var m = Regex.Match(s ?? "", @"\d{1,2}[./]\d{1,2}[./]\d{4}|\d{4}-\d{2}-\d{2}");
        var text = m.Success ? m.Value : s;
        return DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
    }

    private static int? ParseInt(string? s)
    {
        var m = Regex.Match(s ?? "", @"\d+");
        return m.Success ? int.Parse(m.Value) : null;
    }
}
