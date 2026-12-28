namespace SupplierService.Domain.Entities;

public enum RiskTier
{
    LOW,
    MEDIUM,
    HIGH
}

public enum SupplierStatus
{
    PROSPECT,
    UNDER_REVIEW,
    APPROVED,
    REJECTED,
    SUSPENDED
}

public sealed class Supplier
{
    private Supplier(
        string supplierId,
        string legalName,
        string countryCode,
        string? taxId,
        string? registrationNumber,
        RiskTier riskTier,
        SupplierStatus onboardingStatus,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        SupplierId = supplierId;
        LegalName = legalName;
        CountryCode = countryCode;
        TaxId = taxId;
        RegistrationNumber = registrationNumber;
        RiskTier = riskTier;
        OnboardingStatus = onboardingStatus;
        Version = version;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public string SupplierId { get; }
    public string LegalName { get; }
    public string CountryCode { get; }
    public string? TaxId { get; }
    public string? RegistrationNumber { get; }
    public RiskTier RiskTier { get; }
    public SupplierStatus OnboardingStatus { get; }
    public int Version { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }

    public static Supplier Create(
        string legalName,
        string countryCode,
        string? taxId,
        string? registrationNumber,
        RiskTier riskTier,
        DateTimeOffset? now = null)
    {
        DateTimeOffset timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string supplierId = $"sup_{Guid.NewGuid():N}";

        return new Supplier(
            supplierId,
            legalName.Trim(),
            countryCode.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(taxId) ? null : taxId.Trim(),
            string.IsNullOrWhiteSpace(registrationNumber) ? null : registrationNumber.Trim(),
            riskTier,
            SupplierStatus.PROSPECT,
            version: 1,
            createdAt: timestamp,
            updatedAt: timestamp);
    }

    public static Supplier Rehydrate(
        string supplierId,
        string legalName,
        string countryCode,
        string? taxId,
        string? registrationNumber,
        RiskTier riskTier,
        SupplierStatus onboardingStatus,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
        => new(
            supplierId,
            legalName,
            countryCode,
            taxId,
            registrationNumber,
            riskTier,
            onboardingStatus,
            version,
            createdAt,
            updatedAt);
}
