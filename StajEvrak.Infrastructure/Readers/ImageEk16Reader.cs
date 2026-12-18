using StajEvrak.Core.Interfaces;
using StajEvrak.Infrastructure.Ocr;

namespace StajEvrak.Infrastructure.Readers;

// JPEG / PNG olarak yüklenen (taranmış veya fotoğrafı çekilmiş) Ek-16'yı OCR ile okur
public class ImageEk16Reader : Ek16ReaderBase
{
    private readonly IOcrEngine _ocr;

    public ImageEk16Reader(IOcrEngine ocr) => _ocr = ocr;

    public override bool CanRead(string extension) =>
        extension is ".jpg" or ".jpeg" or ".png";

    protected override (Func<string, string?> Student, Func<string, string?> Company) ReadFields(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);

        var result = OcrFormParser.Parse(ms.ToArray(), _ocr);
        UsedOcr = true;
        Employer = result.Employer;
        StampFound = result.StampFound;     // Onay kutuları OCR ile güvenilir kontrol edilemiyor → null kalır
        return (result.Student, result.Company);
    }
}
