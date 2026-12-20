using System.Collections.Concurrent;
using System.Threading.Channels;

namespace StajEvrak.Infrastructure.Services;

// Yüklenen belgelerin arka planda analiz edilmesi için kuyruk (madde 4.5).
// Yükleme isteği belgeyi kuyruğa atıp hemen döner; DocumentAnalysisWorker kuyruktan alıp belgeyi okur.
public class DocumentAnalysisQueue
{
    private readonly Channel<int> _channel = Channel.CreateUnbounded<int>();
    private readonly ConcurrentDictionary<int, byte> _pending = new();      // Kuyrukta bekleyen belgeler
    private readonly ConcurrentDictionary<int, string> _errors = new();     // Okunamayan belgelerin hata mesajı

    public void Enqueue(int documentId)
    {
        if (!_pending.TryAdd(documentId, 0)) return;   // Zaten kuyrukta
        _errors.TryRemove(documentId, out _);
        _channel.Writer.TryWrite(documentId);
    }

    public IAsyncEnumerable<int> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);

    public void MarkDone(int documentId, string? error)
    {
        _pending.TryRemove(documentId, out _);
        if (error != null) _errors[documentId] = error;
    }

    public bool IsPending(int documentId) => _pending.ContainsKey(documentId);

    public string? GetError(int documentId) => _errors.TryGetValue(documentId, out var e) ? e : null;
}
