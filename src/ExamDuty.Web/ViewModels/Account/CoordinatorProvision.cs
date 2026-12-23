using System.ComponentModel.DataAnnotations;

namespace ExamDuty.Web.ViewModels.Account;

public sealed class CoordinatorProvision
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;
    [Required, StringLength(128, MinimumLength = 12)]
    public string Password { get; set; } = string.Empty;
}
