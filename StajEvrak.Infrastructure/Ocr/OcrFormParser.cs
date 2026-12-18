using StajEvrak.Core.Interfaces;
using StajEvrak.Core.Services;

namespace StajEvrak.Infrastructure.Ocr;

// Taranmış Ek-16 görüntüsünde etiketlerin yerini bulup her etiketin yanındaki değeri çıkarır.
// Görüntüde tablo çizgisi bilgisi olmadığı için hücreler etiketlerin konumundan hesaplanır:
//   - Bir etiketin satırı: kendisinden sonra gelen ilk alt etikete kadar
//   - Sol sütundaki etiketin değeri: aynı satırdaki sağ sütun etiketine kadar
public static class OcrFormParser
{
    // Ek-16'da etiketlerin basılı hâli (sol sütun / sağ sütun)
    private static readonly string[] StudentLeft =
        { "T.C. KİMLİK NO/ UYRUĞU", "ADI SOYADI", "DOĞUM TARİHİ", "ÖĞRENCİ NUMARASI", "İKAMETGÂH ADRESİ" };
    private static readonly string[] StudentRight =
        { "BÖLÜMÜ", "DAHA ÖNCE YAPTIĞI STAJ GÜN SAYISI", "ÖĞRETİM YILI", "E-POSTA ADRESİ /TELEFON NO", "SAĞLIK YARDIM STATÜSÜ" };
    private static readonly string[] CompanyLeft =
        { "ADI", "HİZMET ALANI", "TELEFON NO", "FAX NO", "E-POSTA ADRESİ", "WEB ADRESİ", "MÜHENDİS SAYISI", "ADRES BİLGİSİ" };
    private static readonly string[] CompanyRight =
        { "YURTDIŞI STAJIMI", "STAJ BAŞLAMA TARİHİ", "STAJ BİTİŞ TARİHİ", "STAJ GÜN SAYISI",
          "HAFTA SONU ÇALIŞILIYOR MU", "ÇALIŞAN SAYISI", "ÜCRET ALIYOR MU" };

    private static readonly string[] EmployerLeft = { "ADI SOYADI", "GÖREV / UNVANI", "E-POSTA ADRESİ", "TELEFON NO" };
    private static readonly string[] EmployerRight = { "İMZA / KAŞE" };

    // Görüntü farklı büyütmelerle 3 kez okunur, her alan için çoğunluğun okuduğu değer seçilir
    private static readonly float[] Scales = { 1f, 1.5f, 2f };

    private record Word(int Index, string Text, string Folded, double L, double T, double R, double B)
    {
        public double Cx => (L + R) / 2;
        public double Cy => (T + B) / 2;
    }

    private record Box(double L, double T, double R, double B, HashSet<int> Ids);

    private record PassResult(Dictionary<string, string> Student, Dictionary<string, string> Company,
                              Dictionary<string, string> Employer, bool StampFound);

    // Okuma sonucu: üç bölümün etiket → değer fonksiyonları ve kaşe bulunup bulunmadığı
    public record Result(Func<string, string?> Student, Func<string, string?> Company,
                         Func<string, string?> Employer, bool? StampFound);

    public static Result Parse(byte[] image, IOcrEngine ocr)
    {
        var passes = new List<PassResult>();
        foreach (var scale in Scales)
        {
            var result = ParsePass(ocr.Recognize(image, scale));
            if (result != null) passes.Add(result);
        }

        if (passes.Count == 0)
            throw new InvalidDataException("Görüntüde Ek-16 formu tanınamadı (bölüm başlıkları okunamadı). " +
                                           "Belgeyi düz, iyi ışıkta ve en az 300 dpi tarayıp tekrar yükleyin.");

        var student = Vote(passes.Select(p => p.Student).ToList(), StudentLeft.Concat(StudentRight));
        var company = Vote(passes.Select(p => p.Company).ToList(), CompanyLeft.Concat(CompanyRight));
        var employer = Vote(passes.Select(p => p.Employer).ToList(), EmployerLeft);

        // Kaşe yazısı herhangi bir okumada görüldüyse var say; görülmediyse "belirlenemedi" (el imzası okunamaz)
        bool? stamp = passes.Any(p => p.StampFound) ? true : null;

        return new Result(
            Lookup(student, StudentLeft.Concat(StudentRight).ToArray()),
            Lookup(company, CompanyLeft.Concat(CompanyRight).ToArray()),
            Lookup(employer, EmployerLeft),
            stamp);
    }

    // Her alan için: okumaların en az yarısında bulunmalı; aralarından diğerlerine en çok benzeyen seçilir
    private static Dictionary<string, string> Vote(List<Dictionary<string, string>> passes, IEnumerable<string> labels)
    {
        var result = new Dictionary<string, string>();
        foreach (var label in labels)
        {
            var candidates = passes.Where(p => p.ContainsKey(label)).Select(p => p[label]).ToList();
            if (candidates.Count == 0 || candidates.Count * 2 < passes.Count) continue;

            result[label] = candidates
                .OrderByDescending(x => candidates.Sum(y => TextSimilarity.Similarity(x, y)))
                .ThenByDescending(x => x.Length)
                .First();
        }
        return result;
    }

    // Ek16ReaderBase "T.C. KİMLİK NO", "E-POSTA" gibi kısa etiketlerle sorar: tam eşleşme, yoksa başlangıç eşleşmesi
    private static Func<string, string?> Lookup(Dictionary<string, string> values, string[] labels) => label =>
    {
        var key = TextSimilarity.Fold(label);
        var name = labels.FirstOrDefault(l => TextSimilarity.Fold(l) == key)
                   ?? labels.FirstOrDefault(l => TextSimilarity.Fold(l).StartsWith(key));
        return name != null && values.TryGetValue(name, out var value) ? value : null;
    };

    private static PassResult? ParsePass(IReadOnlyList<OcrWord> raw)
    {
        // Tek harflik gürültüleri ("|", "o", "İ") at; tek rakamlar kalsın (ör. mühendis sayısı "6")
        var words = new List<Word>();
        foreach (var w in raw)
        {
            var folded = TextSimilarity.Fold(w.Text);
            if (folded.Length == 0 || (folded.Length == 1 && !char.IsDigit(folded[0]))) continue;
            words.Add(new Word(words.Count, w.Text.Trim(), folded, w.Left, w.Top, w.Right, w.Bottom));
        }
        if (words.Count == 0) return null;

        // Bölüm başlıkları büyük harfle yazılı; giriş paragrafındaki küçük harfli metinle karışmasın
        // (OCR birkaç harfi küçük okuyabilir, bu yüzden "çoğunluğu büyük harf" yeterli)
        var studentHeader = FindLabel(words, "ÖĞRENCİNİN", double.MinValue, double.MaxValue, upperOnly: true);
        var companyHeader = FindLabel(words, "STAJ YAPILAN YERİN", double.MinValue, double.MaxValue, upperOnly: true);
        var employerHeader = FindLabel(words, "İŞVEREN VEYA", double.MinValue, double.MaxValue, upperOnly: true);
        if (studentHeader == null || companyHeader == null || companyHeader.T <= studentHeader.B) return null;

        // Bölüm, başlığın ortasından başlar (başlık kutusu bazen ilk satırın üstüne taşabiliyor)
        double pageRight = words.Max(w => w.R);
        var student = ReadSection(words, StudentLeft, StudentRight, (studentHeader.T + studentHeader.B) / 2,
                                  companyHeader.T, pageRight);
        var company = ReadSection(words, CompanyLeft, CompanyRight, (companyHeader.T + companyHeader.B) / 2,
                                  employerHeader?.T ?? double.MaxValue, pageRight);

        // İşveren/yetkili bölümü: başlığından "ÖĞRENCİNİN ONAYI" başlığına kadar
        var employer = new Dictionary<string, string>();
        bool stamp = false;
        if (employerHeader != null)
        {
            double top = (employerHeader.T + employerHeader.B) / 2;
            var approvalHeader = FindLabel(words, "ÖĞRENCİNİN ONAYI", employerHeader.B, double.MaxValue, upperOnly: true);
            double bottom = approvalHeader?.T ?? employerHeader.B + 12 * (employerHeader.B - employerHeader.T);

            employer = ReadSection(words, EmployerLeft, EmployerRight, top, bottom, pageRight);

            // Kaşe: "İmza / Kaşe" kutusunda matbu yazı dışında en az 2 anlamlı kelime (firma adı, adres...) varsa
            var signLabel = FindLabel(words, "İMZA / KAŞE", top, bottom);
            if (signLabel != null)
            {
                stamp = words.Count(w => !signLabel.Ids.Contains(w.Index) &&
                                         w.Cx > signLabel.L - 20 && w.Cy > top && w.Cy < bottom &&
                                         w.Folded.Length >= 3 && !w.Folded.StartsWith("IMZA") &&
                                         !w.Folded.StartsWith("KASE")) >= 2;
            }
        }

        return new PassResult(student, company, employer, stamp);
    }

    private static Dictionary<string, string> ReadSection(List<Word> words, string[] left, string[] right,
                                                          double top, double bottom, double pageRight)
    {
        var found = new List<(string Name, Box Box, bool IsLeft)>();
        found.AddRange(FindColumn(words, left, top, bottom).Select(x => (x.Name, x.Box, true)));
        found.AddRange(FindColumn(words, right, top, bottom).Select(x => (x.Name, x.Box, false)));

        // Etiketlerin kendi kelimeleri değer olarak alınmasın
        var labelWords = found.SelectMany(f => f.Box.Ids).ToHashSet();
        var result = new Dictionary<string, string>();

        foreach (var (name, b, isLeft) in found)
        {
            double tol = (b.B - b.T) * 0.8;                                   // Satır yüksekliğine göre tolerans
            var below = found.Where(o => o.Box.T > b.T + tol).Select(o => o.Box.T).ToList();
            double rowTop = b.T - tol / 2;
            double rowBottom = below.Count > 0 ? below.Min() - tol / 2 : bottom;
            // Son satır en fazla birkaç satır yüksekliğinde olabilir (alttaki başka tablolara taşmasın)
            rowBottom = Math.Min(rowBottom, b.B + 7 * (b.B - b.T));

            // Sol sütundaki değer, sağ sütunun başladığı yere kadardır.
            // (Sağ sütunun en alt satırından aşağıdaki satırlar, ör. "Adres Bilgisi", tüm genişliği kaplar.)
            double xLimit = pageRight + 1;
            var rightLabels = found.Where(o => !o.IsLeft).Select(o => o.Box).ToList();
            if (isLeft && rightLabels.Count > 0 && b.T <= rightLabels.Max(o => o.T) + tol)
                xLimit = rightLabels.Min(o => o.L);

            var text = string.Join(" ", words
                .Where(w => !labelWords.Contains(w.Index) &&
                            w.Cx > b.R + 3 && w.Cx < xLimit &&
                            w.Cy >= rowTop && w.Cy < rowBottom)
                .Select(w => w.Text)).Trim();               // OCR okuma sırası zaten yukarıdan aşağı, soldan sağa

            if (text.Length > 0) result[name] = text;
        }
        return result;
    }

    // Bir sütundaki etiketleri bulur. Etiketler formda yukarıdan aşağı belli bir sırada olduğu için
    // sırayı bozan eşleşme (ör. "Adı" etiketinin aşağıdaki başka tabloda bulunması) yanlış kabul edilip atılır.
    private static List<(string Name, Box Box)> FindColumn(List<Word> words, string[] labels, double top, double bottom)
    {
        var found = new List<(string Name, Box Box)>();
        foreach (var name in labels)
            if (FindLabel(words, name, top, bottom) is { } b) found.Add((name, b));

        return found
            .Where((x, i) => found.Skip(i + 1).All(later => later.Box.T > x.Box.T))
            .ToList();
    }

    // Etiketi oluşturan ardışık kelimeleri bulur (PdfEk16Reader.FindLabel ile aynı fikir)
    private static Box? FindLabel(List<Word> words, string label, double yMin, double yMax, bool upperOnly = false)
    {
        var key = TextSimilarity.Fold(label);

        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (w.T < yMin || w.T >= yMax) continue;
            if (upperOnly && w.Text.Count(char.IsUpper) < w.Text.Count(char.IsLower)) continue;
            if (!(key.StartsWith(w.Folded) || w.Folded.StartsWith(key))) continue;

            var acc = "";
            int j = i;
            while (j < words.Count && acc.Length < key.Length)
                acc += words[j++].Folded;

            if (acc.StartsWith(key))
            {
                var group = words.GetRange(i, j - i);
                return new Box(group.Min(x => x.L), group.Min(x => x.T), group.Max(x => x.R), group.Max(x => x.B),
                               group.Select(x => x.Index).ToHashSet());
            }
        }
        return null;
    }
}
