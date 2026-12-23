using System.Diagnostics;
using ExamDuty.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ExamDuty.Web.Controllers;

public sealed class HomeController : Controller
{
    [HttpGet("/about")]
    public IActionResult About() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    [Route("status/{code:int}")]
    public IActionResult StatusPage(int code)
    {
        var status = code is >= 400 and <= 599 ? code : 404;
        Response.StatusCode = status;
        return View("Status", status);
    }
}
