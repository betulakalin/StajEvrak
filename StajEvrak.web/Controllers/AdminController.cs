using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StajEvrak.Core.Entities;
using StajEvrak.Infrastructure.Data;
using StajEvrak.Infrastructure.Services;
using StajEvrak.web.Models;

namespace StajEvrak.web.Controllers;

[Authorize(Roles = "Admin")]
public class AdminController : Controller
{
    private readonly AppDbContext _db;
    private readonly DatasetService _dataset;
    private readonly DocumentService _docs;
    private readonly Ek16Service _ek16;
    private readonly ReportService _reports;
    private readonly Ek17Service _ek17;
    private readonly GoogleFormService _googleForm;
    private readonly GoogleFormStore _formStore;

    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public AdminController(AppDbContext db, DatasetService dataset, DocumentService docs, Ek16Service ek16,
                           ReportService reports, Ek17Service ek17, GoogleFormService googleForm,
                           GoogleFormStore formStore)
    {
        _db = db;
        _dataset = dataset;
        _docs = docs;
        _ek16 = ek16;
        _reports = reports;
        _ek17 = ek17;
        _googleForm = googleForm;
        _formStore = formStore;
    }

    public IActionResult Index() => View();

    // ---------- Öğrenci hesapları ----------
    public async Task<IActionResult> Users()
    {
        var students = await _db.Students.OrderBy(s => s.Username).ToListAsync();
        return View(students);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(int id)
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null) return NotFound();

        user.Unlock();
        await _db.SaveChangesAsync();

        TempData["Message"] = $"{user.Username} hesabının kilidi açıldı.";
        return RedirectToAction(nameof(Users));
    }

    // ---------- Giriş logları ----------
    public async Task<IActionResult> LoginLogs()
    {
        var logs = await _db.LoginLogs
            .OrderByDescending(l => l.Timestamp)
            .Take(100)
            .ToListAsync();
        return View(logs);
    }

    // ---------- Veri seti ----------
    public async Task<IActionResult> Dataset()
    {
        var vm = new DatasetPageViewModel { Records = await _dataset.GetAllAsync() };
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Dataset(IFormFile? file)
    {
        ImportResult result;

        if (file == null || file.Length == 0)
        {
            result = new ImportResult { Errors = { "Lütfen bir dosya seçin." } };
        }
        else
        {
            using var stream = file.OpenReadStream();
            result = await _dataset.ImportAsync(stream, file.FileName);
        }

        var vm = new DatasetPageViewModel
        {
            Records = await _dataset.GetAllAsync(),
            Result = result
        };
        return View(vm);
    }

    // ---------- Belgeler: filtreleme ----------
    public async Task<IActionResult> Documents([FromQuery] DocumentFilter filter)
    {
        var vm = new AdminDocumentsViewModel
        {
            Filter = filter,
            Rows = await _reports.SearchAsync(filter),
            Departments = await _reports.GetDepartmentsAsync()
        };
        return View(vm);
    }

    // Ekrandaki filtrelerle aynı listeyi Excel olarak indirir
    public async Task<IActionResult> ExportDocuments([FromQuery] DocumentFilter filter)
    {
        var rows = await _reports.SearchAsync(filter);
        return File(_reports.ExportExcel(rows), XlsxType, $"staj_belgeleri_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    // ---------- Ek-17 (Staj Başvuru Listesi) ----------
    // Madde 4.7: Ek-17, tamamlanan başvurulardan oluşturulur (ekrandaki diğer filtreler de uygulanır)
    public async Task<IActionResult> Ek17([FromQuery] DocumentFilter filter)
    {
        var rows = await _reports.SearchAsync(filter);
        var ids = rows.Where(r => r.Document.Status == DocumentStatus.Tamamlandi)
                      .Select(r => r.Document.Id)
                      .ToList();

        if (ids.Count == 0)
        {
            TempData["Error"] = "Ek-17 için filtrelere uyan Tamamlandı statüsünde belge yok.";
            return RedirectToAction(nameof(Documents), filter);
        }

        var file = await _ek17.CreateAsync(ids, filter.Department);
        return File(file, XlsxType, $"EK-17_Staj_Basvuru_Listesi_{DateTime.Now:yyyyMMdd}.xlsx");
    }

    // Tek öğrencinin Ek-17'si
    public async Task<IActionResult> Ek17ForDocument(int id)
    {
        var doc = await _docs.GetWithStudentAsync(id);
        if (doc == null) return NotFound();
        if (doc.Status != DocumentStatus.Tamamlandi)
        {
            TempData["Error"] = "Ek-17 sadece Tamamlandı statüsündeki belgeler için oluşturulabilir.";
            return RedirectToAction(nameof(DocumentDetails), new { id });
        }

        var file = await _ek17.CreateAsync(new[] { id }, null);
        return File(file, XlsxType, $"EK-17_{doc.Student.StudentNo}.xlsx");
    }

    // ---------- Google Form ----------
    [HttpGet]
    public IActionResult GoogleForm() => View(new GoogleFormPageViewModel { Settings = _formStore.Load() });

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult GoogleForm(string? prefilledUrl)
    {
        var (settings, error) = GoogleFormSettings.Parse(prefilledUrl);
        if (settings == null)
            return View(new GoogleFormPageViewModel { Settings = _formStore.Load(), Url = prefilledUrl, Error = error });

        _formStore.Save(settings);
        TempData["Message"] = "Google Form bağlantısı doğrulandı ve kaydedildi.";
        return RedirectToAction(nameof(GoogleForm));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendToGoogleForm(int id)
    {
        var result = await _googleForm.SendAsync(id);
        if (result.Success) TempData["Message"] = "Bilgiler Google Form'a gönderildi.";
        else TempData["Error"] = result.Error;

        return RedirectToAction(nameof(DocumentDetails), new { id });
    }

    // ---------- Raporlar / istatistikler ----------
    public async Task<IActionResult> Reports() => View(await _reports.GetStatisticsAsync());

    public async Task<IActionResult> DocumentDetails(int id)
    {
        var doc = await _docs.GetWithStudentAsync(id);
        if (doc == null) return NotFound();

        var vm = new AdminDocumentDetailsViewModel { Document = doc };
        vm.Manual = await _ek16.GetAsync(id, DataSource.Manual);
        if (vm.Manual != null)
            vm.Report = await _ek16.BuildReportAsync(doc, vm.Manual);

        return View(vm);
    }

    public async Task<IActionResult> DownloadDocument(int id)
    {
        var (doc, path) = await _docs.GetFileAsync(id);
        if (doc == null || !System.IO.File.Exists(path)) return NotFound();

        return PhysicalFile(path, DocumentService.GetContentType(doc.Extension), doc.OriginalFileName);
    }

    // ---------- Belge bilgilerini düzenleme (Tamamlandı dahil) ----------
    [HttpGet]
    public async Task<IActionResult> EditDocument(int id)
    {
        var doc = await _docs.GetWithStudentAsync(id);
        if (doc == null) return NotFound();

        var manual = await _ek16.GetAsync(id, DataSource.Manual);
        var vm = new DocumentDetailsViewModel
        {
            Document = doc,
            Form = manual == null ? new Ek16FormViewModel() : Ek16FormViewModel.FromEntity(manual)
        };
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditDocument(int id, Ek16FormViewModel form)
    {
        var doc = await _docs.GetWithStudentAsync(id);
        if (doc == null) return NotFound();

        if (!ModelState.IsValid)
            return View(new DocumentDetailsViewModel { Document = doc, Form = form });

        var result = await _ek16.SaveByAdminAsync(id, form.ToEntity());
        if (result.Success) TempData["Message"] = "Belge bilgileri güncellendi.";
        else TempData["Error"] = result.Error;

        return RedirectToAction(nameof(DocumentDetails), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteDocument(int id)
    {
        var result = await _docs.CompleteAsync(id);
        if (!result.Success)
        {
            TempData["Error"] = result.Error;
            return RedirectToAction(nameof(DocumentDetails), new { id });
        }

        // Tamamlanan belgenin bilgileri otomatik olarak Google Form'a gönderilir
        var sent = await _googleForm.SendAsync(id);
        if (sent.Success)
            TempData["Message"] = "Belge Tamamlandı statüsüne geçirildi ve bilgiler Google Form'a gönderildi.";
        else
        {
            TempData["Message"] = "Belge Tamamlandı statüsüne geçirildi.";
            TempData["Error"] = "Google Form'a gönderilemedi: " + sent.Error +
                                " Sorunu giderip \"Google Form'a Gönder\" ile tekrar deneyebilirsiniz.";
        }

        return RedirectToAction(nameof(DocumentDetails), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDocument(int id)
    {
        var result = await _docs.DeleteByAdminAsync(id);
        if (result.Success) TempData["Message"] = "Belge silindi.";
        else TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Documents));
    }
}