using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using StajEvrak.Core.Entities;
using StajEvrak.Core.Interfaces;
using StajEvrak.Core.Services;
using StajEvrak.Core.Validation;
using StajEvrak.Infrastructure.Data;

namespace StajEvrak.Infrastructure.Services;

public class Ek16Report
{
    public List<ComparisonItem> DocumentComparison { get; set; } = new();
    public List<ComparisonItem> DatasetComparison { get; set; } = new();
    public List<string> Messages { get; } = new();   // Hata: belge onaylanmaz
    public List<string> Warnings { get; } = new();   // Bilgi: onayı engellemez
    public List<ValidationIssue> RuleIssues { get; set; } = new();   // Doğrulama kuralları (Bölüm 6)
    public string DatasetBasis { get; set; } = "Formda";             // Veri seti neyle karşılaştırıldı: "Belgede" / "Formda"

    public bool HasErrors => Messages.Any()
                             || DocumentComparison.Any(i => !i.IsMatch)
                             || DatasetComparison.Any(i => !i.IsMatch)
                             || RuleIssues.Any(i => i.Severity == Severity.Error);
}

public class Ek16Service
{
    private readonly AppDbContext _db;
    private readonly DocumentService _docs;
    private readonly IEnumerable<IEk16Reader> _readers;
    private readonly IEnumerable<ValidationRule> _rules;

    // Taranmış belgede en az bu kadar alan okunamazsa belge "okunamadı" sayılır
    private const int MaxUnreadableFields = 8;

    public Ek16Service(AppDbContext db, DocumentService docs, IEnumerable<IEk16Reader> readers,
                       IEnumerable<ValidationRule> rules)
    {
        _db = db;
        _docs = docs;
        _readers = readers;
        _rules = rules;
    }

    public Task<Ek16Data?> GetAsync(int documentId, DataSource source) =>
        _db.Ek16Data.FirstOrDefaultAsync(x => x.DocumentId == documentId && x.Source == source);

    public async Task<OperationResult> SaveManualAsync(int studentId, int documentId, Ek16Data input)
    {
        var doc = await _db.Documents.FirstOrDefaultAsync(d => d.Id == documentId && d.StudentId == studentId);
        if (doc == null)
            return new OperationResult(false, "Belge bulunamadı.");

        if (doc.Status is DocumentStatus.Onaylandi or DocumentStatus.Tamamlandi)
            return new OperationResult(false, "Onaylanmış belgenin bilgileri değiştirilemez.");

        var existing = await GetAsync(documentId, DataSource.Manual);
        if (existing == null)
        {
            input.DocumentId = documentId;
            input.Source = DataSource.Manual;
            _db.Ek16Data.Add(input);
        }
        else
        {
            existing.CopyFrom(input);
        }

        // Statü akışı: (Hatalı → Yüklendi) → İnceleniyor → Hatalı/Eksik veya Onaylandı
        if (doc.Status == DocumentStatus.HataliEksik) doc.ChangeStatus(DocumentStatus.Yuklendi);
        doc.ChangeStatus(DocumentStatus.Inceleniyor);

        var report = await BuildReportAsync(doc, input);
        doc.ChangeStatus(report.HasErrors ? DocumentStatus.HataliEksik : DocumentStatus.Onaylandi);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Aynı form iki kez gönderildiyse (ör. "Kaydet"e çift tıklama) ilk istek zaten kaydetmiştir
            return new OperationResult(false, "Form aynı anda iki kez gönderildi. Sayfayı yenileyip sonucu kontrol edin.");
        }
        return new OperationResult(true);
    }

    // Admin, Tamamlandı dahil her belgenin bilgilerini düzeltebilir (forum 3. soru).
    // Statü değişmez; düzeltilmiş bilgilerin kontrol raporu belge detayında yeniden hesaplanır.
    public async Task<OperationResult> SaveByAdminAsync(int documentId, Ek16Data input)
    {
        var doc = await _db.Documents.FindAsync(documentId);
        if (doc == null)
            return new OperationResult(false, "Belge bulunamadı.");

        var existing = await GetAsync(documentId, DataSource.Manual);
        if (existing == null)
        {
            input.DocumentId = documentId;
            input.Source = DataSource.Manual;
            _db.Ek16Data.Add(input);
        }
        else
        {
            existing.CopyFrom(input);
        }

        await _db.SaveChangesAsync();
        return new OperationResult(true);
    }

    public async Task<Ek16Report> BuildReportAsync(Document doc, Ek16Data manual)
    {
        var report = new Ek16Report();

        // 1) Belgeden okunanlar ile form
        var (extracted, error) = await GetOrExtractAsync(doc);
        if (extracted != null)
        {
            report.DocumentComparison = Ek16Comparer.CompareWithDocument(manual, extracted);

            if (extracted.ReadByOcr)
            {
                int unreadable = report.DocumentComparison.Count(i => i.Expected == Ek16Comparer.Unreadable);
                if (unreadable >= MaxUnreadableFields)
                    report.Messages.Add($"Taranmış belgede {unreadable} alan okunamadı. Belgeyi düz, iyi ışıkta ve " +
                                        "en az 300 dpi tarayıp yeniden yükleyin.");
                else
                    report.Warnings.Add("Belge taranmış görüntüden (OCR) okundu. Küçük okuma farkları tolere edildi; " +
                                        "okunamayan alanlar \"(okunamadı)\" olarak gösterildi.");
            }
        }
        else if (error != null)
            report.Messages.Add(error);
        else
            report.Warnings.Add($"'{doc.Extension}' türündeki belgeler otomatik okunamıyor. " +
                               "Otomatik karşılaştırma için belgeyi Word (.docx), PDF, JPEG veya PNG olarak yükleyin.");

        // 2) Veri seti ile form
        // Kayıt önce hesabın öğrenci numarasıyla, bulunamazsa belgedeki / formdaki numarayla aranır.
        // Numaralardaki baştaki/sondaki boşluklar eşleşmeyi bozmasın diye kırpılır.
        var student = await _db.Students.FindAsync(doc.StudentId);
        var candidateNos = new[] { student?.StudentNo, extracted?.StudentNo, manual.StudentNo }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Distinct()
            .ToList();

        StudentRecord? record = null;
        foreach (var no in candidateNos)
        {
            record = await _db.StudentRecords.FirstOrDefaultAsync(r => r.StudentNo.Trim() == no);
            if (record != null) break;
        }

        if (record != null && student != null && student.StudentNo.Trim() != record.StudentNo.Trim())
            report.Warnings.Add($"Hesabınızdaki öğrenci numarası ({student.StudentNo}) veri setinde yok; " +
                                $"belgedeki numara ({record.StudentNo}) ile eşleştirildi.");

        // Madde 4.3: Ek-16'daki bilgiler veri setiyle karşılaştırılır (belge okunamadıysa formdaki bilgiler)
        if (record == null)
            report.Messages.Add("Öğrenci numaranız veri setinde bulunamadı. Lütfen yöneticiyle iletişime geçin.");
        else
        {
            report.DatasetComparison = Ek16Comparer.CompareWithRecord(extracted ?? manual, record);
            report.DatasetBasis = extracted != null ? "Belgede" : "Formda";
        }

        // 3) Doğrulama kuralları (Bölüm 6): her kural kendi kontrolünü yapar
        var ctx = new RuleContext(manual, doc.UploadedAt);
        report.RuleIssues = _rules.SelectMany(r => r.Validate(ctx)).ToList();

        // 4) Belgenin kendisi: işveren bölümü, imza/kaşe, onay kutuları (madde 4.5)
        if (extracted != null)
            report.RuleIssues.AddRange(DocumentIntegrityCheck.Check(extracted));

        return report;
    }

    // ---------- Arka plan analizi ve API (madde 4.5) ----------

    // Arka plan işçisi yüklemeden hemen sonra bunu çağırır: belge okunur ve sonuç saklanır
    public async Task<string?> AnalyzeAsync(int documentId)
    {
        var doc = await _db.Documents.FindAsync(documentId);
        if (doc == null) return "Belge bulunamadı.";
        if (!_readers.Any(r => r.CanRead(doc.Extension)))
            return $"'{doc.Extension}' türündeki belgeler otomatik okunamıyor.";

        var (_, error) = await GetOrExtractAsync(doc);
        return error;
    }

    // API cevabı: belgeden hangi alanlar okundu, hangileri boş/okunamadı, imza-kaşe ve onay kutusu durumu
    public async Task<DocumentAnalysis> GetAnalysisAsync(Document doc, string? error, bool pending)
    {
        var e = await GetAsync(doc.Id, DataSource.Extracted);
        var result = new DocumentAnalysis
        {
            DocumentId = doc.Id,
            FileName = doc.OriginalFileName,
            Status = doc.Status.ToString(),
            Ready = e != null,
            Pending = pending && e == null,
            Error = e == null ? error : null,
            ReadByOcr = e?.ReadByOcr ?? false
        };
        if (e == null) return result;

        void Add(string section, string field, string? value, bool optional = false) =>
            result.Fields.Add(new AnalysisField(section, field, value, string.IsNullOrWhiteSpace(value), optional));

        Add("Öğrenci", "Ad Soyad", e.FullName);
        Add("Öğrenci", "Kimlik No", e.NationalId);
        Add("Öğrenci", "Uyruk", e.Nationality);
        Add("Öğrenci", "Öğrenci No", e.StudentNo);
        Add("Öğrenci", "Doğum Tarihi", e.BirthDate?.ToString("dd.MM.yyyy"));
        Add("Öğrenci", "Bölüm", e.Department);
        Add("Öğrenci", "Öğretim Yılı", e.AcademicTerm);
        Add("Öğrenci", "E-posta", e.Email);
        Add("Öğrenci", "Telefon", e.Phone);
        Add("Öğrenci", "İkametgâh Adresi", e.Address);
        Add("Öğrenci", "Önceki Staj Günü", e.PreviousInternshipDays?.ToString());
        Add("Öğrenci", "Sağlık Yardım Statüsü", e.HealthStatus, optional: e.ReadByOcr);   // Kutucuk OCR ile okunmuyor
        Add("Staj Yeri", "Firma Adı", e.CompanyName);
        Add("Staj Yeri", "Firma Adresi", e.CompanyAddress);
        Add("Staj Yeri", "Firma Telefonu", e.CompanyPhone);
        Add("Staj Yeri", "Firma Faks", e.CompanyFax, optional: true);
        Add("Staj Yeri", "Firma E-posta", e.CompanyEmail);
        Add("Staj Yeri", "Mühendis Sayısı", e.EngineerCount?.ToString());
        Add("Staj Yeri", "Staj Başlangıç", e.InternshipStart?.ToString("dd.MM.yyyy"));
        Add("Staj Yeri", "Staj Bitiş", e.InternshipEnd?.ToString("dd.MM.yyyy"));
        Add("Staj Yeri", "Staj Gün Sayısı", e.WorkDaysCount?.ToString());
        Add("İşveren", "Adı Soyadı", e.EmployerName);
        Add("İşveren", "Görev / Unvanı", e.EmployerTitle);
        Add("İşveren", "E-posta", e.EmployerEmail);
        Add("İşveren", "Telefon", e.EmployerPhone);
        Add("İşveren", "İmza / Kaşe", e.HasStamp switch { true => "Var", false => null, null => "Belirlenemedi" });
        Add("Onaylar", "Öğrenci ve danışman onay kutuları",
            e.ApprovalsEmpty switch { true => "Boş (doğru)", false => "Doldurulmuş", null => "Kontrol edilmedi" });

        result.Issues = DocumentIntegrityCheck.Check(e).ToList();
        return result;
    }

    // Aynı belge aynı anda iki yerden (arka plan işçisi ve form kaydı) okunmasın diye belge başına kilit
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> ExtractLocks = new();

    // Belge bir kez okunur ve sonuç veritabanına kaydedilir; sonraki seferlerde oradan alınır
    private async Task<(Ek16Data? Data, string? Error)> GetOrExtractAsync(Document doc)
    {
        var gate = ExtractLocks.GetOrAdd(doc.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            return await ExtractOnceAsync(doc);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<(Ek16Data? Data, string? Error)> ExtractOnceAsync(Document doc)
    {
        var existing = await GetAsync(doc.Id, DataSource.Extracted);
        if (existing != null) return (existing, null);

        // Çok biçimlilik: uzantıya uyan okuyucu çalışma anında seçilir
        var reader = _readers.FirstOrDefault(r => r.CanRead(doc.Extension));
        if (reader == null) return (null, null);

        var (_, path) = await _docs.GetFileAsync(doc.Id);
        if (!File.Exists(path)) return (null, "Belge dosyası sunucuda bulunamadı.");

        Ek16Data data;
        try
        {
            await using var fs = File.OpenRead(path);
            data = reader.Read(fs);
        }
        catch (Exception ex)
        {
            return (null, "Belge okunamadı: " + ex.Message);
        }

        data.DocumentId = doc.Id;
        data.Source = DataSource.Extracted;
        _db.Ek16Data.Add(data);
        await _db.SaveChangesAsync();
        return (data, null);
    }
}

// API cevabı (JSON olarak döner): /api/analysis/{belgeId}
public record AnalysisField(string Section, string Field, string? Value, bool Empty, bool Optional);

public class DocumentAnalysis
{
    public int DocumentId { get; set; }
    public string FileName { get; set; } = "";
    public string Status { get; set; } = "";
    public bool Ready { get; set; }          // Belge okundu mu?
    public bool Pending { get; set; }        // Arka planda okunmayı bekliyor mu?
    public string? Error { get; set; }
    public bool ReadByOcr { get; set; }
    public List<AnalysisField> Fields { get; set; } = new();
    public List<ValidationIssue> Issues { get; set; } = new();
}
