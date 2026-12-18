using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using StajEvrak.Core.Entities;
using StajEvrak.Core.Services;
using StajEvrak.Infrastructure.Data;

namespace StajEvrak.Infrastructure.Services;

// Admin belge listesinin filtreleri. Sorgu dizesinden dolar: /Admin/Documents?Status=Onaylandi&Search=zeynep
public class DocumentFilter
{
    public DocumentStatus? Status { get; set; }
    public string? Search { get; set; }        // Ad soyad, kullanıcı adı, öğrenci no veya firma
    public string? Department { get; set; }
    public DateTime? From { get; set; }        // Yüklenme tarihi aralığı
    public DateTime? To { get; set; }
}

// Listede bir satır: belge + öğrencinin girdiği bilgilerden özet
public record DocumentRow(
    Document Document,
    string? FullName,
    string? Department,
    string? CompanyName,
    DateTime? InternshipStart,
    DateTime? InternshipEnd,
    int? WorkDays,
    bool ReadByOcr);

public record CountItem(string Name, int Count);

public class ReportStatistics
{
    public int TotalDocuments { get; set; }
    public int TotalStudents { get; set; }
    public int StudentsWithDocument { get; set; }
    public int CompletedStudents { get; set; }
    public List<CountItem> ByStatus { get; set; } = new();
    public List<CountItem> ByDepartment { get; set; } = new();
    public List<CountItem> ByCompany { get; set; } = new();
    public List<CountItem> ByInternshipMonth { get; set; } = new();
    public List<CountItem> ByFileType { get; set; } = new();
    public double? AverageWorkDays { get; set; }
    public double? ApprovalRate { get; set; }          // Sonuçlanan belgelerin yüzde kaçı onaylandı
    public int OcrDocuments { get; set; }
    public int SuccessfulLoginsLastWeek { get; set; }
    public int FailedLoginsLastWeek { get; set; }
}

// Admin sayfası için filtreleme, istatistik ve Excel dışa aktarma
public class ReportService
{
    private static readonly CultureInfo Tr = new("tr-TR");
    private readonly AppDbContext _db;

    public ReportService(AppDbContext db) => _db = db;

    public async Task<List<DocumentRow>> SearchAsync(DocumentFilter f)
    {
        // 1) Veritabanında yapılabilen filtreler
        var query = _db.Documents.Include(d => d.Student).AsQueryable();

        if (f.Status != null)
        {
            var status = f.Status.Value;
            query = query.Where(d => d.Status == status);
        }
        if (f.From != null)
        {
            var from = f.From.Value.Date;
            query = query.Where(d => d.UploadedAt >= from);
        }
        if (f.To != null)
        {
            var end = f.To.Value.Date.AddDays(1);          // Bitiş gününü de dahil et
            query = query.Where(d => d.UploadedAt < end);
        }

        var rows = await ToRowsAsync(await query.OrderByDescending(d => d.UploadedAt).ToListAsync());

        // 2) Ek-16 bilgileri ayrı tabloda olduğu için arama ve bölüm filtresi bellekte yapılır
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var key = f.Search.Trim().ToUpper(Tr);
            rows = rows.Where(r =>
                    Contains(r.FullName, key) || Contains(r.Document.Student.Username, key) ||
                    Contains(r.Document.Student.StudentNo, key) || Contains(r.CompanyName, key))
                .ToList();
        }
        if (!string.IsNullOrWhiteSpace(f.Department))
        {
            rows = rows.Where(r => string.Equals(r.Department?.Trim(), f.Department.Trim(),
                                                 StringComparison.CurrentCultureIgnoreCase))
                       .ToList();
        }

        return rows;
    }

    // Filtre kutusundaki bölüm listesi: veri setindeki ve formlardaki bölümler
    public async Task<List<string>> GetDepartmentsAsync()
    {
        var fromRecords = await _db.StudentRecords.Select(r => r.Department).ToListAsync();
        var fromForms = await _db.Ek16Data
            .Where(x => x.Source == DataSource.Manual && x.Department != null)
            .Select(x => x.Department!)
            .ToListAsync();

        return fromRecords.Concat(fromForms)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(d => d, StringComparer.Create(Tr, true))
            .ToList();
    }

    public async Task<ReportStatistics> GetStatisticsAsync()
    {
        var rows = await SearchAsync(new DocumentFilter());
        var weekAgo = DateTime.Now.AddDays(-7);
        var logins = await _db.LoginLogs.Where(l => l.Timestamp >= weekAgo).ToListAsync();

        var finished = rows.Count(r => r.Document.Status is DocumentStatus.HataliEksik
                                       or DocumentStatus.Onaylandi or DocumentStatus.Tamamlandi);
        var approved = rows.Count(r => r.Document.Status is DocumentStatus.Onaylandi or DocumentStatus.Tamamlandi);
        var workDays = rows.Where(r => r.WorkDays != null).Select(r => r.WorkDays!.Value).ToList();

        return new ReportStatistics
        {
            TotalDocuments = rows.Count,
            TotalStudents = await _db.Students.CountAsync(),
            StudentsWithDocument = rows.Select(r => r.Document.StudentId).Distinct().Count(),
            CompletedStudents = rows.Where(r => r.Document.Status == DocumentStatus.Tamamlandi)
                                    .Select(r => r.Document.StudentId).Distinct().Count(),

            ByStatus = Enum.GetValues<DocumentStatus>()
                .Select(s => new CountItem(StatusText(s), rows.Count(r => r.Document.Status == s)))
                .ToList(),

            ByDepartment = rows
                .GroupBy(r => string.IsNullOrWhiteSpace(r.Department) ? "(belirtilmemiş)" : r.Department.Trim())
                .Select(g => new CountItem(g.Key, g.Count()))
                .OrderByDescending(x => x.Count).ToList(),

            // "Marmara Teknoloji A.Ş." ile "MARMARA TEKNOLOJİ AŞ" aynı firma sayılsın
            ByCompany = rows
                .Where(r => !string.IsNullOrWhiteSpace(r.CompanyName))
                .GroupBy(r => TextSimilarity.Fold(r.CompanyName))
                .Select(g => new CountItem(g.First().CompanyName!.Trim(), g.Count()))
                .OrderByDescending(x => x.Count).Take(10).ToList(),

            ByInternshipMonth = rows
                .Where(r => r.InternshipStart != null)
                .GroupBy(r => new DateTime(r.InternshipStart!.Value.Year, r.InternshipStart.Value.Month, 1))
                .OrderBy(g => g.Key)
                .Select(g => new CountItem(g.Key.ToString("MMMM yyyy", Tr), g.Count()))
                .ToList(),

            ByFileType = rows
                .GroupBy(r => r.Document.Extension.TrimStart('.').ToUpperInvariant())
                .Select(g => new CountItem(g.Key, g.Count()))
                .OrderByDescending(x => x.Count).ToList(),

            AverageWorkDays = workDays.Count > 0 ? workDays.Average() : null,
            ApprovalRate = finished > 0 ? 100.0 * approved / finished : null,
            OcrDocuments = rows.Count(r => r.ReadByOcr),
            SuccessfulLoginsLastWeek = logins.Count(l => l.IsSuccess),
            FailedLoginsLastWeek = logins.Count(l => !l.IsSuccess)
        };
    }

    // Filtrelenmiş listeyi Excel dosyasına çevirir
    public byte[] ExportExcel(List<DocumentRow> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Belgeler");

        string[] headers =
        {
            "Öğrenci No", "Ad Soyad", "Kullanıcı Adı", "Bölüm", "Firma",
            "Staj Başlangıç", "Staj Bitiş", "Staj Gün Sayısı", "Dosya", "Yüklenme", "Durum", "Okuma"
        };
        for (int i = 0; i < headers.Length; i++)
            ws.Cell(1, i + 1).Value = headers[i];

        int row = 2;
        foreach (var r in rows)
        {
            ws.Cell(row, 1).Value = r.Document.Student.StudentNo;
            ws.Cell(row, 2).Value = r.FullName ?? "";
            ws.Cell(row, 3).Value = r.Document.Student.Username;
            ws.Cell(row, 4).Value = r.Department ?? "";
            ws.Cell(row, 5).Value = r.CompanyName ?? "";
            ws.Cell(row, 6).Value = r.InternshipStart?.ToString("dd.MM.yyyy") ?? "";
            ws.Cell(row, 7).Value = r.InternshipEnd?.ToString("dd.MM.yyyy") ?? "";
            ws.Cell(row, 8).Value = r.WorkDays?.ToString() ?? "";
            ws.Cell(row, 9).Value = r.Document.OriginalFileName;
            ws.Cell(row, 10).Value = r.Document.UploadedAt.ToString("dd.MM.yyyy HH:mm");
            ws.Cell(row, 11).Value = StatusText(r.Document.Status);
            ws.Cell(row, 12).Value = r.ReadByOcr ? "OCR (taranmış)" : "Dijital";
            row++;
        }

        ws.Row(1).Style.Font.Bold = true;
        ws.Range(1, 1, Math.Max(row - 1, 1), headers.Length).SetAutoFilter();
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // Belgeleri, öğrencinin forma girdiği bilgilerle (yoksa veri setindeki bilgilerle) birleştirir
    private async Task<List<DocumentRow>> ToRowsAsync(List<Document> docs)
    {
        var ids = docs.Select(d => d.Id).ToList();
        var ek16 = await _db.Ek16Data.Where(x => ids.Contains(x.DocumentId)).ToListAsync();

        var manual = ek16.Where(x => x.Source == DataSource.Manual).ToDictionary(x => x.DocumentId);
        var ocr = ek16.Where(x => x.Source == DataSource.Extracted && x.ReadByOcr)
                      .Select(x => x.DocumentId).ToHashSet();

        var studentNos = docs.Select(d => d.Student.StudentNo).Distinct().ToList();
        var records = await _db.StudentRecords.Where(r => studentNos.Contains(r.StudentNo))
                                              .ToDictionaryAsync(r => r.StudentNo);

        return docs.Select(d =>
        {
            manual.TryGetValue(d.Id, out var m);
            records.TryGetValue(d.Student.StudentNo, out var rec);
            return new DocumentRow(d,
                m?.FullName ?? rec?.FullName,
                m?.Department ?? rec?.Department,
                m?.CompanyName,
                m?.InternshipStart,
                m?.InternshipEnd,
                m?.WorkDaysCount,
                ocr.Contains(d.Id));
        }).ToList();
    }

    private static bool Contains(string? text, string upperKey) =>
        text != null && text.ToUpper(Tr).Contains(upperKey);

    public static string StatusText(DocumentStatus s) => s switch
    {
        DocumentStatus.Yuklendi => "Yüklendi",
        DocumentStatus.Inceleniyor => "İnceleniyor",
        DocumentStatus.HataliEksik => "Hatalı / Eksik",
        DocumentStatus.Onaylandi => "Onaylandı",
        DocumentStatus.Tamamlandi => "Tamamlandı",
        _ => s.ToString()
    };
}
