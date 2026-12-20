using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StajEvrak.Infrastructure.Services;

namespace StajEvrak.web.Controllers;

// Belge analiz API'si (madde 4.5): hangi alanların okunduğunu, hangilerinin boş/hatalı olduğunu JSON olarak döner.
// Belge detay sayfaları bu cevabı okuyup okunabilir bir rapor olarak gösterir.
[ApiController]
[Route("api/analysis")]
[Authorize]
public class AnalysisApiController : ControllerBase
{
    private readonly DocumentService _docs;
    private readonly Ek16Service _ek16;
    private readonly DocumentAnalysisQueue _queue;

    public AnalysisApiController(DocumentService docs, Ek16Service ek16, DocumentAnalysisQueue queue)
    {
        _docs = docs;
        _ek16 = ek16;
        _queue = queue;
    }

    // GET /api/analysis/5
    [HttpGet("{documentId:int}")]
    public async Task<ActionResult<DocumentAnalysis>> Get(int documentId)
    {
        var doc = await _docs.GetWithStudentAsync(documentId);
        if (doc == null) return NotFound();

        // Öğrenci sadece kendi belgesini görebilir, admin hepsini
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (!User.IsInRole("Admin") && doc.StudentId != userId)
            return StatusCode(StatusCodes.Status403Forbidden);

        var analysis = await _ek16.GetAnalysisAsync(doc, _queue.GetError(documentId), _queue.IsPending(documentId));

        // Daha önce kuyruğa girmemiş (ör. bu özellikten önce yüklenmiş) belgeyi şimdi kuyruğa al
        if (!analysis.Ready && analysis.Error == null && !analysis.Pending)
        {
            _queue.Enqueue(documentId);
            analysis.Pending = true;
        }

        return analysis;
    }
}
