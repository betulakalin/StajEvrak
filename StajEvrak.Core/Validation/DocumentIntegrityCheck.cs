using StajEvrak.Core.Entities;

namespace StajEvrak.Core.Validation;

// Madde 4.5: Belgenin kendisinde boş alan, imza/kaşe ve onay kutusu kontrolü.
// Diğer kurallar öğrencinin girdiği forma bakar; bu kontrol belgeden OKUNAN veriye bakar.
public static class DocumentIntegrityCheck
{
    private const string RuleName = "Belge bütünlüğü";

    public static IEnumerable<ValidationIssue> Check(Ek16Data scanned)
    {
        // Taranmış belgede okunamamak boş olmak anlamına gelmez → uyarı; dijital belgede boşluk kesin → hata
        var missing = scanned.ReadByOcr ? Severity.Warning : Severity.Error;
        string suffix = scanned.ReadByOcr ? " (taranmış belgede okunamadı, gözle kontrol edin)" : "";

        var employerFields = new (string Label, string? Value)[]
        {
            ("Adı Soyadı", scanned.EmployerName),
            ("Görev / Unvanı", scanned.EmployerTitle),
            ("E-posta adresi", scanned.EmployerEmail),
            ("Telefon No", scanned.EmployerPhone)
        };
        foreach (var (label, value) in employerFields)
        {
            if (string.IsNullOrWhiteSpace(value))
                yield return new ValidationIssue(RuleName, missing,
                    $"İşveren/yetkili bölümünde \"{label}\" boş{suffix}.");
        }

        if (scanned.HasStamp == false)
            yield return new ValidationIssue(RuleName, Severity.Error,
                "İşveren/yetkili imza ve kaşesi bulunamadı. Belge işyerine imzalatılıp kaşeletilmelidir.");
        else if (scanned.HasStamp == null)
            yield return new ValidationIssue(RuleName, Severity.Warning,
                "İmza/kaşe otomatik doğrulanamadı; yönetici belgeyi açıp gözle kontrol etmelidir.");

        if (scanned.ApprovalsEmpty == false)
            yield return new ValidationIssue(RuleName, Severity.Error,
                "\"Öğrencinin Onayı\" ve \"Staj Danışmanı Onayı\" kutuları boş bırakılmalıdır.");
    }
}
