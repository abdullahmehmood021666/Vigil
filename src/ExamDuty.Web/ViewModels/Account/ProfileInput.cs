using System.ComponentModel.DataAnnotations;

namespace ExamDuty.Web.ViewModels.Account;

public sealed class ProfileInput
{
    [Required, StringLength(100), Display(Name = "Display name")]
    public string DisplayName { get; set; } = string.Empty;
}
