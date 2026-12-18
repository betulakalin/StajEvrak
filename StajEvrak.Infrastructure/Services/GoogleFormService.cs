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

// Tamamlanan belgenin bilgilerini Google Form'a yanıt olarak gönderir
public class GoogleFormService
{
    private readonly HttpClient _http;
    private readonly GoogleFormStore _store;
    private readonly AppDbContext _db;

    public GoogleFormService(HttpClient http, GoogleFormStore store, AppDbContext db)
    {
        _http = http;
        _store = store;
        _db = db;
    }

    public async Task<OperationResult> SendAsync(int documentId)
    {
        var settings = _store.Load();
        if (settings == null)
            return new OperationResult(false,
                "Google Form ayarlanmamış. Admin Paneli → Google Form Ayarları'ndan form linkini girin.");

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
                                                  "Form soruları değiştiyse Google Form Ayarları'ndan linki yeniden girin.");

            return new OperationResult(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new OperationResult(false, "Google'a bağlanılamadı: " + ex.Message);
        }
    }
}
