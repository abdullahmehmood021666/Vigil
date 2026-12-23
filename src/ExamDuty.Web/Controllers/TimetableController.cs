using System.Text.Json;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExamDuty.Web.Controllers;

[Route("timetable"), Authorize(Policy = "ExamOperations"), AutoValidateAntiforgeryToken]
public sealed class TimetableController(TimetableService service) : Controller
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private const int _maxBytes = 512 * 1024;

    [HttpGet("")]
    public IActionResult Index() => View();

    [HttpGet("sample.json")]
    public IActionResult Sample()
    {
        var entry = new TimetableEntry(1, "DEMO-1A", new DateOnly(2027, 2, 1), "Example Systems",
            "Example Instructor", "DEMO-1A/2027-02-01", false);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(entry, _json)));
        var data = new TimetableDataset("Fictional sample timetable", "DEMO-TT", "Fictional Demonstration", "fictional-sample.json",
            digest, "Fictional sample timetable", "Sample", "Sample", "Session I", new(8, 30), new(11, 0), null, [entry]);
        return File(JsonSerializer.SerializeToUtf8Bytes(data, _json), "application/json", "vigil-timetable-sample.json");
    }

    [HttpPost("preview"), RequestSizeLimit(_maxBytes + 8192)]
    public async Task<IActionResult> PreviewAsync(IFormFile? dataset, bool excludeFlagged, CancellationToken ct)
    {
        if (dataset is null || dataset.Length is <= 0 or > _maxBytes
            || !string.Equals(Path.GetExtension(dataset.FileName), ".json", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("", "Choose a JSON dataset no larger than 512 KB.");
            return View("Index");
        }
        using var reader = new StreamReader(dataset.OpenReadStream());
        var content = await reader.ReadToEndAsync(ct);
        var data = Parse(content);
        if (data is null)
        {
            return View("Index");
        }
        var result = await service.PreviewAsync(data, excludeFlagged, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError("", result.Error!.Message);
            return View("Index");
        }
        ViewData["Dataset"] = content;
        ViewData["ExcludeFlagged"] = excludeFlagged;
        return View("Index", result.Value);
    }

    [HttpPost("import"), RequestSizeLimit(2 * _maxBytes), RequestFormLimits(ValueLengthLimit = _maxBytes)]
    public async Task<IActionResult> ImportAsync(string? dataset, bool excludeFlagged, bool acknowledge, bool demo, CancellationToken ct)
    {
        var data = Parse(dataset);
        if (data is null)
        {
            return View("Index");
        }
        var result = await service.ImportAsync(data, excludeFlagged, acknowledge, demo, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError("", result.Error!.Message);
            var review = await service.PreviewAsync(data, excludeFlagged, ct);
            ViewData["Dataset"] = dataset;
            ViewData["ExcludeFlagged"] = excludeFlagged;
            return View("Index", review.Value);
        }
        TempData["StatusMessage"] = "Timetable imported. Review the period and its room allocation.";
        return LocalRedirect("/campus/allocation");
    }

    private TimetableDataset? Parse(string? content)
    {
        if (!string.IsNullOrWhiteSpace(content) && System.Text.Encoding.UTF8.GetByteCount(content) <= _maxBytes)
        {
            try
            {
                if (JsonSerializer.Deserialize<TimetableDataset>(content, _json) is { } dataset)
                {
                    return dataset;
                }
            }
            catch (JsonException)
            {
                // The upload is data only. Report validation without echoing its contents.
            }
        }
        ModelState.AddModelError("", "The file does not contain a valid Vigil timetable dataset.");
        return null;
    }
}
