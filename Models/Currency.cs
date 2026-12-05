using System.ComponentModel.DataAnnotations;

namespace DiveCenterManager.Models;

public class Currency
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Currency code is required.")]
    [StringLength(10)]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Currency name is required.")]
    [StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [StringLength(10)]
    public string? Symbol { get; set; }

    public bool IsActive { get; set; } = true;
}
