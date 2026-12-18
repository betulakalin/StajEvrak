using StajEvrak.Core.Interfaces;
using Tesseract;

namespace StajEvrak.Infrastructure.Ocr;

// Tesseract OCR motoru. Motoru açmak pahalı olduğu için uygulama boyunca tek nesne kullanılır (Singleton).
// Tesseract aynı anda tek iş yapabildiği için lock ile sıraya sokuyoruz.
public class TesseractOcrEngine : IOcrEngine, IDisposable
{
    private const int MaxWidth = 5000;          // Çok büyük fotoğraflar gereksiz yavaşlamasın

    private readonly string _tessdataPath;
    private readonly object _lock = new();
    private TesseractEngine? _engine;

    public TesseractOcrEngine(string tessdataPath) => _tessdataPath = tessdataPath;

    public IReadOnlyList<OcrWord> Recognize(byte[] image, float scale = 1f)
    {
        lock (_lock)
        {
            _engine ??= CreateEngine();

            // Ön işleme: gri tonlama → eğikliği düzeltme → büyütme
            using var original = Pix.LoadFromMemory(image);
            using var gray = original.Depth == 32 ? original.ConvertRGBToGray() : original.Clone();
            using var straight = gray.Deskew();
            scale = Math.Min(scale, (float)MaxWidth / straight.Width);
            using var prepared = Math.Abs(scale - 1f) < 0.01f ? straight.Clone() : straight.Scale(scale, scale);

            using var page = _engine.Process(prepared);
            using var it = page.GetIterator();

            var words = new List<OcrWord>();
            it.Begin();
            do
            {
                var text = it.GetText(PageIteratorLevel.Word);
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!it.TryGetBoundingBox(PageIteratorLevel.Word, out var r)) continue;

                words.Add(new OcrWord(text.Trim(), r.X1, r.Y1, r.X2, r.Y2));
            } while (it.Next(PageIteratorLevel.Word));

            return words;
        }
    }

    private TesseractEngine CreateEngine()
    {
        var file = Path.Combine(_tessdataPath, "tur.traineddata");
        if (!File.Exists(file))
            throw new InvalidOperationException(
                $"OCR dil dosyası bulunamadı: {file}. tur.traineddata dosyasını StajEvrak.web/tessdata klasörüne koyun.");

        return new TesseractEngine(_tessdataPath, "tur", EngineMode.Default);
    }

    public void Dispose() => _engine?.Dispose();
}
