namespace StajEvrak.Core.Entities;

public class Ek16Data
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public DataSource Source { get; set; }

    // Belge taranmış görüntüden (OCR) mi okundu? Öyleyse karşılaştırma toleranslı yapılır.
    public bool ReadByOcr { get; set; }

    // Öğrenci bilgileri
    public string? FullName { get; set; }
    public string? NationalId { get; set; }
    public string? Nationality { get; set; }
    public string? StudentNo { get; set; }
    public DateTime? BirthDate { get; set; }
    public string? Department { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? AcademicTerm { get; set; }
    public int? PreviousInternshipDays { get; set; }
    public string? HealthStatus { get; set; }          // Ek-16'daki kutucuk numarası: "1" - "6"

    // Staj bilgileri
    public DateTime? InternshipStart { get; set; }
    public DateTime? InternshipEnd { get; set; }
    public int? WorkDaysCount { get; set; }
    public string? SelectedWorkDays { get; set; }      // "1,2,3,4,5" (Pazartesi=1 ... Pazar=0)

    // İşyeri bilgileri
    public string? CompanyName { get; set; }
    public string? CompanyAddress { get; set; }
    public string? CompanyPhone { get; set; }
    public string? CompanyFax { get; set; }
    public string? CompanyEmail { get; set; }
    public int? EngineerCount { get; set; }
    public string? EngineerDepartment { get; set; }    // Mühendis sayısı 5'ten azsa sorulur

    // Belgedeki işveren/yetkili bölümü ve onay kutuları (madde 4.5). Sadece belgeden okunan kayıtta dolar.
    public string? EmployerName { get; set; }
    public string? EmployerTitle { get; set; }
    public string? EmployerEmail { get; set; }
    public string? EmployerPhone { get; set; }
    public bool? HasStamp { get; set; }           // İmza/kaşe var mı? null = otomatik belirlenemedi
    public bool? ApprovalsEmpty { get; set; }     // Öğrenci ve danışman onay kutuları boş mu? null = belirlenemedi

    public void CopyFrom(Ek16Data o)
    {
        FullName = o.FullName; NationalId = o.NationalId; Nationality = o.Nationality;
        StudentNo = o.StudentNo; BirthDate = o.BirthDate; Department = o.Department;
        Email = o.Email; Phone = o.Phone; Address = o.Address; AcademicTerm = o.AcademicTerm;
        PreviousInternshipDays = o.PreviousInternshipDays; HealthStatus = o.HealthStatus;
        InternshipStart = o.InternshipStart; InternshipEnd = o.InternshipEnd; WorkDaysCount = o.WorkDaysCount;
        SelectedWorkDays = o.SelectedWorkDays;
        CompanyName = o.CompanyName; CompanyAddress = o.CompanyAddress; CompanyPhone = o.CompanyPhone;
        CompanyFax = o.CompanyFax; CompanyEmail = o.CompanyEmail; EngineerCount = o.EngineerCount;
        EngineerDepartment = o.EngineerDepartment;
    }
}
