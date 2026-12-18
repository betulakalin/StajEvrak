namespace StajEvrak.Core.Interfaces;

// OCR'ın bulduğu tek bir kelime ve görüntüdeki yeri (piksel; y aşağı doğru artar)
public record OcrWord(string Text, int Left, int Top, int Right, int Bottom);

public interface IOcrEngine
{
    // scale: görüntü okunmadan önce bu oranda büyütülür (küçük taramalarda daha iyi sonuç verir)
    IReadOnlyList<OcrWord> Recognize(byte[] image, float scale = 1f);
}
