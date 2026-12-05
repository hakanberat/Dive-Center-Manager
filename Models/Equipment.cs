using System.ComponentModel.DataAnnotations;

namespace DiveCenterManager.Models;

public class Equipment : IValidatableObject
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Equipment name is required.")]
    [StringLength(150)]
    public string Name { get; set; } = string.Empty;

    [StringLength(100)]
    public string? Category { get; set; }

    [StringLength(100)]
    public string? SerialNumber { get; set; }

    [StringLength(100)]
    public string? Brand { get; set; }

    [StringLength(100)]
    public string? Model { get; set; }

    [Range(0, 10000, ErrorMessage = "Quantity cannot be negative.")]
    public int Quantity { get; set; } = 1;

    [StringLength(1000)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    [Range(
        typeof(decimal),
        "0",
        "9999999999.99",
        ErrorMessage = "Unit price cannot be negative.")]
    public decimal? UnitPrice { get; set; }

    public int? CurrencyId { get; set; }

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (UnitPrice.HasValue != CurrencyId.HasValue)
        {
            yield return new ValidationResult(
                "Unit price and currency must be provided together.",
                [nameof(UnitPrice), nameof(CurrencyId)]);
        }

        if (CurrencyId.HasValue && CurrencyId.Value < 1)
        {
            yield return new ValidationResult(
                "Currency is invalid.",
                [nameof(CurrencyId)]);
        }
    }
}
