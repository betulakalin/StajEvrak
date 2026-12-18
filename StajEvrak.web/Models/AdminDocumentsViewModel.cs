using StajEvrak.Infrastructure.Services;

namespace StajEvrak.web.Models;

public class AdminDocumentsViewModel
{
    public DocumentFilter Filter { get; set; } = new();
    public List<DocumentRow> Rows { get; set; } = new();
    public List<string> Departments { get; set; } = new();
}
