using System.Globalization;
using System.Text;

namespace StajEvrak.Core.Services;

// OCR sonuçlarını karşılaştırmak için yardımcı metotlar
public static class TextSimilarity
{
    private static readonly CultureInfo Tr = new("tr-TR");

    // "Bölümü" → "BOLUMU": büyük harf, Türkçe karakterler sadeleşir, boşluk/noktalama atılır.
    // OCR bazen "Ö" yerine "O" okuduğu için etiketleri ve değerleri bu şekilde karşılaştırıyoruz.
    public static string Fold(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").ToUpper(Tr))
        {
            char c = ch switch
            {
                'Ç' => 'C', 'Ğ' => 'G', 'İ' => 'I', 'Ö' => 'O', 'Ş' => 'S', 'Ü' => 'U',
                'Â' => 'A', 'Î' => 'I', 'Û' => 'U',
                _ => ch
            };
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    // 0 ile 1 arası benzerlik: 1 = aynı. (1 - düzenleme uzaklığı / uzun olanın boyu)
    public static double Similarity(string? a, string? b)
    {
        var x = Fold(a);
        var y = Fold(b);
        int max = Math.Max(x.Length, y.Length);
        return max == 0 ? 1 : 1.0 - (double)Levenshtein(x, y) / max;
    }

    // Kısa metnin, uzun metnin içindeki en benzer parçasına benzerliği.
    // OCR bir değerin yanına komşu hücreden fazladan yazı eklediğinde ("Yazılım Mühendisliği 0c0cmp0")
    // değerin kendisi doğru okunmuş olabilir; bu durumda değer uzun metnin içinde aranır.
    public static double PartialSimilarity(string? a, string? b)
    {
        var x = Fold(a);
        var y = Fold(b);
        if (x.Length == 0 || y.Length == 0) return x.Length == y.Length ? 1 : 0;

        var (shortText, longText) = x.Length <= y.Length ? (x, y) : (y, x);
        if (shortText.Length < 5) return Similarity(a, b);      // Çok kısa metinlerde yanıltıcı olur

        double best = 0;
        for (int i = 0; i + shortText.Length <= longText.Length; i++)
        {
            int distance = Levenshtein(shortText, longText.Substring(i, shortText.Length));
            best = Math.Max(best, 1.0 - (double)distance / shortText.Length);
        }
        return best;
    }

    // İki metni birbirine çevirmek için gereken en az harf ekleme/silme/değiştirme sayısı
    public static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(prev[j] + 1, curr[j - 1] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }
}
