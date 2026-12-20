using StajEvrak.Infrastructure.Services;

namespace StajEvrak.web.Services;

// Arka planda sürekli çalışan servis (madde 4.5): kuyruğa düşen her belgeyi okur ve sonucu saklar.
// Böylece öğrenci belgeyi yükledikten sonra beklemeden devam edebilir; OCR arka planda yapılır.
public class DocumentAnalysisWorker : BackgroundService
{
    private readonly DocumentAnalysisQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DocumentAnalysisWorker> _log;

    public DocumentAnalysisWorker(DocumentAnalysisQueue queue, IServiceScopeFactory scopes,
                                  ILogger<DocumentAnalysisWorker> log)
    {
        _queue = queue;
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var documentId in _queue.ReadAllAsync(stoppingToken))
        {
            string? error;
            try
            {
                // Her belge için ayrı bir kapsam (scope): DbContext gibi istek başına servisler burada oluşur
                using var scope = _scopes.CreateScope();
                var ek16 = scope.ServiceProvider.GetRequiredService<Ek16Service>();
                error = await ek16.AnalyzeAsync(documentId);
            }
            catch (Exception ex)
            {
                error = "Belge analiz edilemedi: " + ex.Message;
                _log.LogError(ex, "Belge {DocumentId} analiz edilemedi", documentId);
            }
            _queue.MarkDone(documentId, error);
        }
    }
}
