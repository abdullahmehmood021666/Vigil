using System.ComponentModel.DataAnnotations;

namespace ExamDuty.Web.ViewModels.Account;

public sealed class PasswordChange
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")]
    public string Current { get; set; } = string.Empty;
    [Required, StringLength(128), DataType(DataType.Password), Display(Name = "New password")]
    public string New { get; set; } = string.Empty;
    [Required, Compare(nameof(New), ErrorMessage = "The confirmation must match the new password."), DataType(DataType.Password), Display(Name = "Confirm new password")]
    public string Confirm { get; set; } = string.Empty;
}
