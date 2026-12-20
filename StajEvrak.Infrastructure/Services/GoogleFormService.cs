using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StajEvrak.Core.Entities;
using StajEvrak.Core.Services;
using StajEvrak.Infrastructure.Data;

namespace StajEvrak.Infrastructure.Services;

// Google Form bilgileri: form kimliği ve her sorunun "entry" numarası (Ek17Row.FormQuestions sırasıyla)
public class GoogleFormSettings
{
    public string FormId { get; set; } = "";
    public List<string> EntryIds { get; set; } = new();
    public string PrefilledUrl { get; set; } = "";
    public DateTime SavedAt { get; set; }

    public string ResponseUrl => $"https://docs.google.com/forms/d/e/{FormId}/formResponse";

    // Admin'in yapıştırdığı "önceden doldurulmuş bağlantı"yı doğrular ve çözümler.
    // Örnek: https://docs.google.com/forms/d/e/1FAIpQ.../viewform?usp=pp_url&entry.111=a&entry.222=b ...
    public static (GoogleFormSettings? Settings, string? Error) Parse(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return (null, "Geçerli bir link girin.");

        if (uri.Host != "docs.google.com")
            return (null, "Link docs.google.com ile başlamalı (forms.gle kısa linkleri kabul edilmez).");

        var path = Regex.Match(uri.AbsolutePath, @"^/forms/d/e/([\w-]+)/viewform");
        if (!path.Success)
            return (null, "Bu bir Google Form linki değil. Link \".../forms/d/e/.../viewform?...\" şeklinde olmalı.");

        var entries = Regex.Matches(uri.Query, @"entry\.(\d+)=([^&]*)")
            .Select(m => (Id: m.Groups[1].Value,
                          Value: Uri.UnescapeDataString(m.Groups[2].Value.Replace('+', ' '))))
            .ToList();

        int expected = Ek17Row.FormQuestions.Length;
        if (entries.Count != expected)
            return (null, $"Linkte {entries.Count} soru bulundu, {expected} olmalı. " +
                          "\"Önceden doldurulmuş bağlantı al\" ekranında her soruya bir şey yazdığınızdan emin olun.");

        // Sorular a, b, c ... diye doldurulduysa harfe göre, değilse linkteki sıraya göre eşleştir
        const string letters = "abcdefghijklmn";
        bool byLetter = entries.All(e => e.Value.Length == 1 && letters.Contains(e.Value)) &&
                        entries.Select(e => e.Value).Distinct().Count() == entries.Count;
        var ids = byLetter
            ? entries.OrderBy(e => letters.IndexOf(e.Value)).Select(e => e.Id).ToList()
            : entries.Select(e => e.Id).ToList();

        return (new GoogleFormSettings
        {
            FormId = path.Groups[1].Value,
            EntryIds = ids,
            PrefilledUrl = url.Trim(),
            SavedAt = DateTime.Now
        }, null);
    }
}

// Ayarları App_Data/googleform.json dosyasında saklar (form değişirse kod değiştirmeden güncellenir)
public class GoogleFormStore
{
    private readonly string _path;

    public GoogleFormStore(string path) => _path = path;

    public GoogleFormSettings? Load()
    {
        if (!File.Exists(_path)) return null;
        return JsonSerializer.Deserialize<GoogleFormSettings>(File.ReadAllText(_path));
    }

    public void Save(GoogleFormSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
}

// Google Form bağlantısını doğrular, öğrenciye kaydeder ve tamamlanan belgenin bilgilerini forma gönderir
public class GoogleFormService
{
    private readonly HttpClient _http;
    private readonly GoogleFormStore _store;
    private readonly AppDbContext _db;

    // Başlıkları bu orandan benzer olan soru, beklenen soru sayılır ("E-posta" ↔ "E-Posta Adresi" gibi)
    private const double TitleTolerance = 0.75;

    public GoogleFormService(HttpClient http, GoogleFormStore store, AppDbContext db)
    {
        _http = http;
        _store = store;
        _db = db;
    }

    // ---------- Öğrencinin form bağlantısı (madde 4.6) ----------

    public async Task<string?> GetStudentFormUrlAsync(int studentId) =>
        (await _db.Students.FindAsync(studentId))?.GoogleFormUrl;

    public async Task<OperationResult> SaveForStudentAsync(int studentId, string? url)
    {
        var student = await _db.Students.FindAsync(studentId);
        if (student == null)
            return new OperationResult(false, "Öğrenci bulunamadı.");

        var (settings, error) = await ResolveAsync(url);
        if (settings == null)
            return new OperationResult(false, error);

        student.SetGoogleForm(settings.PrefilledUrl, settings.FormId, settings.EntryIds);
        await _db.SaveChangesAsync();
        return new OperationResult(true);
    }

    // Bağlantıyı doğrular ve her sorunun "entry" numarasını bulur.
    //  1) Önceden doldurulmuş bağlantı (entry.X=... içerir) → doğrudan çözülür.
    //  2) Normal form bağlantısı → form sayfası indirilir, sayfadaki soru listesi (FB_PUBLIC_LOAD_DATA_) okunur,
    //     soru başlıkları beklenen 14 soruyla eşleştirilir.
    public async Task<(GoogleFormSettings? Settings, string? Error)> ResolveAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return (null, "Geçerli bir bağlantı girin (https:// ile başlamalı).");

        if (uri.Host != "docs.google.com" && uri.Host != "forms.gle")
            return (null, "Bu bir Google Form bağlantısı değil. Bağlantı docs.google.com/forms/... veya forms.gle/... olmalı.");

        if (uri.Query.Contains("entry."))
            return GoogleFormSettings.Parse(url);

        string html;
        Uri finalUri;
        try
        {
            using var response = await _http.GetAsync(uri);
            finalUri = response.RequestMessage?.RequestUri ?? uri;

            if (finalUri.Host.Contains("accounts.google.com"))
                return (null, "Bu form Google girişi istiyor. Form ayarlarında \"E-posta adreslerini topla\" ve " +
                              "\"Yanıtları 1 ile sınırla\" kapalı olmalı.");
            if (!response.IsSuccessStatusCode)
                return (null, $"Form açılamadı (HTTP {(int)response.StatusCode}). Bağlantının doğru ve formun yayında olduğundan emin olun.");

            html = await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, "Google'a bağlanılamadı: " + ex.Message);
        }

        var formId = Regex.Match(finalUri.AbsolutePath, @"/forms/d/e/([\w-]+)/");
        if (!formId.Success)
            return (null, "Bağlantı formun doldurma sayfasına gitmiyor. Formun \"Gönder\" bölümündeki bağlantıyı girin " +
                          "(düzenleme bağlantısı değil).");

        var questions = ReadQuestions(html);
        if (questions.Count == 0)
            return (null, "Formdaki sorular okunamadı. Formun yayında ve herkese açık olduğundan emin olun.");

        var entryIds = new List<string>();
        var missing = new List<string>();
        foreach (var expected in Ek17Row.FormQuestions)
        {
            var best = questions.OrderByDescending(q => TextSimilarity.Similarity(q.Title, expected)).First();
            if (TextSimilarity.Similarity(best.Title, expected) >= TitleTolerance)
                entryIds.Add(best.EntryId);
            else
                missing.Add(expected);
        }

        if (missing.Count > 0)
            return (null, "Formda şu sorular bulunamadı: " + string.Join(", ", missing) + ".");

        return (new GoogleFormSettings
        {
            FormId = formId.Groups[1].Value,
            EntryIds = entryIds,
            PrefilledUrl = url.Trim(),
            SavedAt = DateTime.Now
        }, null);
    }

    // Google Forms sayfası soruları bir JavaScript dizisinde taşır:
    // FB_PUBLIC_LOAD_DATA_ = [ ..., [ ..., [ [id, "Soru başlığı", açıklama, tür, [[entryId, ...]]], ... ] ] ]
    private static List<(string Title, string EntryId)> ReadQuestions(string html)
    {
        var list = new List<(string Title, string EntryId)>();
        var m = Regex.Match(html, @"FB_PUBLIC_LOAD_DATA_\s*=\s*(.*?);\s*</script>", RegexOptions.Singleline);
        if (!m.Success) return list;

        try
        {
            using var json = JsonDocument.Parse(m.Groups[1].Value);
            foreach (var q in json.RootElement[1][1].EnumerateArray())
            {
                if (q.ValueKind != JsonValueKind.Array || q.GetArrayLength() < 5) continue;
                if (q[1].ValueKind != JsonValueKind.String) continue;
                if (q[4].ValueKind != JsonValueKind.Array || q[4].GetArrayLength() == 0) continue;

                list.Add((q[1].GetString()!, q[4][0][0].GetRawText()));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Sayfa yapısı beklenenden farklıysa soru listesi boş döner → kullanıcıya hata gösterilir
        }
        return list;
    }

    // ---------- Gönderim ----------

    // Öncelik öğrencinin kendi formunda; girmemişse admin'in ayarladığı varsayılan form kullanılır
    public async Task<OperationResult> SendAsync(int documentId)
    {
        var doc = await _db.Documents.Include(d => d.Student).FirstOrDefaultAsync(d => d.Id == documentId);
        if (doc == null)
            return new OperationResult(false, "Belge bulunamadı.");

        var settings = doc.Student.HasGoogleForm
            ? new GoogleFormSettings
              {
                  FormId = doc.Student.GoogleFormId!,
                  EntryIds = doc.Student.GoogleFormEntryIds!.Split(',').ToList()
              }
            : _store.Load();

        if (settings == null)
            return new OperationResult(false,
                "Öğrenci Google Form bağlantısı girmemiş ve varsayılan form ayarlanmamış.");

        var form = await _db.Ek16Data.FirstOrDefaultAsync(x => x.DocumentId == documentId && x.Source == DataSource.Manual);
        if (form == null)
            return new OperationResult(false, "Bu belge için öğrenci bilgileri bulunamadı.");

        // Her soru için "entry.123456=cevap" alanı
        var answers = Ek17Row.From(form).ToFormAnswers();
        var fields = settings.EntryIds.Zip(answers, (id, answer) =>
            new KeyValuePair<string, string>($"entry.{id}", answer));

        try
        {
            using var response = await _http.PostAsync(settings.ResponseUrl, new FormUrlEncodedContent(fields));

            // Form giriş istiyorsa Google, giriş sayfasına yönlendirir
            if (response.RequestMessage?.RequestUri?.Host.Contains("accounts.google.com") == true)
                return new OperationResult(false, "Google Form, yanıt için Google girişi istiyor. Form ayarlarında " +
                                                  "\"E-posta adreslerini topla\" ve \"Yanıtları 1 ile sınırla\" kapalı olmalı.");

            if (!response.IsSuccessStatusCode)
                return new OperationResult(false, $"Google Form yanıtı kabul etmedi (HTTP {(int)response.StatusCode}). " +
                                                  "Form soruları değiştiyse bağlantıyı yeniden girin.");

            return new OperationResult(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new OperationResult(false, "Google'a bağlanılamadı: " + ex.Message);
        }
    }
}
