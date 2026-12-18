using StajEvrak.Infrastructure.Services;

namespace StajEvrak.web.Models;

public class GoogleFormPageViewModel
{
    public GoogleFormSettings? Settings { get; set; }
    public string? Url { get; set; }
    public string? Error { get; set; }
}
