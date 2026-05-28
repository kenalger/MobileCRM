namespace MobileCRM.DTOs.Organizations;

/// <summary>
/// Constrained values for Organization.OrganizationType. Centralised so the
/// service, controllers, and any future module-gating code use the same
/// constants. Keep these uppercase to match the persisted column convention.
/// </summary>
public static class OrganizationTypes
{
    public const string General = "GENERAL";
    public const string Realty = "REALTY";

    public static bool IsValid(string? value) =>
        string.Equals(value, General, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, Realty, StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalises any accepted casing into the canonical uppercase value.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (string.Equals(value, General, StringComparison.OrdinalIgnoreCase)) return General;
        if (string.Equals(value, Realty, StringComparison.OrdinalIgnoreCase)) return Realty;
        return null;
    }
}
