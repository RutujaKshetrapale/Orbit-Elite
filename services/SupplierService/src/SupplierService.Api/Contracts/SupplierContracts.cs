using System.Text.Json.Serialization;
using SupplierService.Domain.Entities;

namespace SupplierService.Api.Contracts;

public sealed record CreateSupplierHttpRequest(
    [property: JsonPropertyName("legal_name")] string LegalName,
    [property: JsonPropertyName("country_code")] string CountryCode,
    [property: JsonPropertyName("tax_id")] string? TaxId,
    [property: JsonPropertyName("registration_number")] string? RegistrationNumber,
    [property: JsonPropertyName("risk_tier")] string RiskTier);

public sealed record SupplierDto(
    [property: JsonPropertyName("supplier_id")] string SupplierId,
    [property: JsonPropertyName("legal_name")] string LegalName,
    [property: JsonPropertyName("country_code")] string CountryCode,
    [property: JsonPropertyName("tax_id")] string? TaxId,
    [property: JsonPropertyName("registration_number")] string? RegistrationNumber,
    [property: JsonPropertyName("risk_tier")] string RiskTier,
    [property: JsonPropertyName("onboarding_status")] string OnboardingStatus,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt)
{
    public static SupplierDto FromDomain(Supplier supplier) => new(
        supplier.SupplierId,
        supplier.LegalName,
        supplier.CountryCode,
        supplier.TaxId,
        supplier.RegistrationNumber,
        supplier.RiskTier.ToString(),
        supplier.OnboardingStatus.ToString(),
        supplier.CreatedAt);
}

public sealed record PagedSuppliersResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<SupplierDto> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("limit")] int Limit);
