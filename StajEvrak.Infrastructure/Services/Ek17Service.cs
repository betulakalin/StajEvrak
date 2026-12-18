using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using StajEvrak.Core.Entities;
using StajEvrak.Core.Services;
using StajEvrak.Infrastructure.Data;

namespace StajEvrak.Infrastructure.Services;

// Fakültenin Ek-17 (Staj Başvuru Listesi) Excel şablonunu öğrencilerin Ek-16 bilgileriyle doldurur
public class Ek17Service
{
    private const string SheetName = "Ek17 Formu";
    private const int FirstRow = 6;          // Şablonda öğrenci satırları 6. satırdan başlar
    private const int TemplateRows = 17;     // Şablonda 17 boş satır var (6-22)
    private const int DateRow = 27;          // "Tarih :" satırı (C27)

    private static readonly CultureInfo Tr = new("tr-TR");
    private readonly AppDbContext _db;
    private readonly string _templatePath;

    public Ek17Service(AppDbContext db, string templatePath)
    {
        _db = db;
        _templatePath = templatePath;
    }

    // Verilen belgelerin öğrenci bilgileriyle Ek-17 oluşturur
    public async Task<byte[]> CreateAsync(IEnumerable<int> documentIds, string? department)
    {
        var ids = documentIds.ToList();
        var forms = await _db.Ek16Data
            .Where(x => ids.Contains(x.DocumentId) && x.Source == DataSource.Manual)
            .ToListAsync();

        return Create(forms.OrderBy(f => f.FullName, StringComparer.Create(Tr, true)).ToList(), department);
    }

    public byte[] Create(List<Ek16Data> forms, string? department)
    {
        if (!File.Exists(_templatePath))
            throw new FileNotFoundException("Ek-17 şablonu bulunamadı: " + _templatePath);

        using var wb = new XLWorkbook(_templatePath);
        var ws = wb.Worksheet(SheetName);

        // Başlık: bölüm ve eğitim-öğretim yılı (filtrede seçilmediyse öğrencilerde en çok geçen)
        var dept = department ?? MostCommon(forms.Select(f => f.Department));
        ws.Cell("B2").Value = $"KOCAELİ ÜNİVERSİTESİ {(dept ?? "……………").ToUpper(Tr)} BÖLÜMÜ";

        var years = MostCommon(forms.Select(f => YearsOf(f.AcademicTerm))) ?? "……-……";
        ws.Cell("B3").Value = $"{years}   EĞİTİM ÖĞRETİM DÖNEMİ STAJ BAŞVURU LİSTESİ";

        // 17'den fazla öğrenci varsa satır ekle (alttaki açıklamalar aşağı kayar)
        int extra = Math.Max(0, forms.Count - TemplateRows);
        if (extra > 0)
            ws.Row(FirstRow + TemplateRows - 1).InsertRowsBelow(extra);

        for (int i = 0; i < forms.Count; i++)
        {
            int r = FirstRow + i;
            var row = Ek17Row.From(forms[i]);

            ws.Cell(r, 2).Value = i + 1;                       // B: Sıra No
            ws.Cell(r, 3).Value = row.FirstName;               // C: Adı
            ws.Cell(r, 4).Value = row.LastName;                // D: Soyadı
            ws.Cell(r, 5).Value = row.IdAndNationality;        // E: T.C. No / Uyruğu
            ws.Cell(r, 6).Value = row.BirthDate;               // F: Doğum Tarihi
            ws.Cell(r, 7).Value = row.HealthStatus;            // G: Sağlık Yardım Statüsü
            ws.Cell(r, 8).Value = row.InternshipStart;         // H: Staj Başlangıç
            ws.Cell(r, 9).Value = row.InternshipEnd;           // I: Staj Bitiş
            ws.Cell(r, 10).Value = row.WorkDays;               // J: Gün Sayısı
            ws.Cell(r, 11).Value = row.AbsentDays;             // K: Devam Etmediği Günler
            ws.Cell(r, 12).Value = row.Abroad;                 // L: Yurtdışı (E/H)
            ws.Cell(r, 13).Value = row.Company;                // M: İşletme Adı-Adresi
        }

        // Eklenen satırların sıra numaraları
        for (int i = TemplateRows; i < forms.Count; i++)
            ws.Cell(FirstRow + i, 2).Value = i + 1;

        // Şablonun sütunları dar: uzun değerler hücreye sığsın, sayfa yatayda tek sayfaya sığsın
        if (forms.Count > 0)
        {
            var data = ws.Range(FirstRow, 2, FirstRow + forms.Count - 1, 13);
            data.Style.Alignment.WrapText = true;
            data.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            data.Style.Font.FontSize = 9;
            ws.Rows(FirstRow, FirstRow + forms.Count - 1).AdjustToContents();
        }
        ws.PageSetup.FitToPages(1, 0);

        ws.Cell(DateRow + extra, 3).Value = $"Tarih : {DateTime.Now:dd.MM.yyyy}";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // "2026-2027 Bahar" → "2026-2027"
    private static string? YearsOf(string? term)
    {
        var m = Regex.Match(term ?? "", @"(\d{4})\s*-\s*(\d{4})");
        return m.Success ? $"{m.Groups[1].Value}-{m.Groups[2].Value}" : null;
    }

    private static string? MostCommon(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v))
              .GroupBy(v => v!.Trim())
              .OrderByDescending(g => g.Count())
              .Select(g => g.Key)
              .FirstOrDefault();
}
