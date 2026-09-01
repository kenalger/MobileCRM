namespace MobileCRM.DTOs.Organizations;

/// <summary>
/// Constrained values for Organization.OrganizationType — the single org
/// classification axis (the former <c>BusinessType</c> was folded into this on
/// 2026-06-17). Centralised so the service, controllers, filters, and the
/// opportunity item-rule code use the same constants. Keep these uppercase to
/// match the persisted column convention.
///
/// Behavior hung off each value:
///   GENERAL       → standard CRM; opportunities can have multiple items.
///   REALTY        → property-focused; opportunities have exactly one item;
///                   unlocks PDMS reservations/inventory modules.
///   MANUFACTURING → opportunities can have multiple items; unlocks the
///                   Convert-to-Dispatch push to Movere (see Skills/connectiontoacs.md).
/// </summary>
public static class OrganizationTypes
{
    public const string General = "GENERAL";
    public const string Realty = "REALTY";
    public const string Manufacturing = "MANUFACTURING";

    public static bool IsValid(string? value) =>
        string.Equals(value, General, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, Realty, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, Manufacturing, StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalises any accepted casing into the canonical uppercase value.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (string.Equals(value, General, StringComparison.OrdinalIgnoreCase)) return General;
        if (string.Equals(value, Realty, StringComparison.OrdinalIgnoreCase)) return Realty;
        if (string.Equals(value, Manufacturing, StringComparison.OrdinalIgnoreCase)) return Manufacturing;
        return null;
    }
}
