using StajEvrak.Core.Entities;

namespace StajEvrak.Core.Validation;

public enum Severity { Error, Warning }

// Raporda görünen tek bir bulgu
public record ValidationIssue(string Rule, Severity Severity, string Message);

// Kuralların ihtiyaç duyduğu bilgiler
public class RuleContext
{
    public Ek16Data Data { get; }
    public DateTime SubmittedAt { get; }    // Belgenin teslim (yüklenme) tarihi

    public RuleContext(Ek16Data data, DateTime submittedAt)
    {
        Data = data;
        SubmittedAt = submittedAt;
    }
}

// Bütün doğrulama kurallarının atası (soyutlama + kalıtım)
public abstract class ValidationRule
{
    public abstract string Name { get; }
    public abstract IEnumerable<ValidationIssue> Validate(RuleContext ctx);

    protected ValidationIssue Error(string message) => new(Name, Severity.Error, message);
    protected ValidationIssue Warning(string message) => new(Name, Severity.Warning, message);
}