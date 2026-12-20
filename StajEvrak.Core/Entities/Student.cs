namespace StajEvrak.Core.Entities;

public class Student : User
{
    public string StudentNo { get; private set; } = null!;

    // Öğrencinin girdiği "staj evrağı teslim" Google Formu (proje dokümanı madde 4.6).
    // Belge Tamamlandı olunca bilgiler bu forma gönderilir.
    public string? GoogleFormUrl { get; private set; }
    public string? GoogleFormId { get; private set; }
    public string? GoogleFormEntryIds { get; private set; }   // "2082092867,1823677644,..." (soru sırasıyla)

    public bool HasGoogleForm => GoogleFormId != null;          // Hesaplanan property, veritabanına yazılmaz

    public override UserRole Role => UserRole.Student;

    private Student() { }
    public Student(string username, string email, string passwordHash, string studentNo)
        : base(username, email, passwordHash)
    {
        StudentNo = studentNo;
    }

    // Form bilgisi sadece bu metotla değişir (kapsülleme): üçü her zaman birlikte güncellenir
    public void SetGoogleForm(string url, string formId, IEnumerable<string> entryIds)
    {
        GoogleFormUrl = url;
        GoogleFormId = formId;
        GoogleFormEntryIds = string.Join(",", entryIds);
    }
}
