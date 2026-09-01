namespace MobileCRM.Services.Meta;

/// <summary>
/// Shared constants for the Meta (Facebook / Messenger) integration.
/// </summary>
public static class MetaConstants
{
    /// <summary>
    /// The <see cref="Models.Source"/> name assigned to every contact that is
    /// auto-created from an inbound Facebook Messenger conversation
    /// (see <c>MetaLeadService.IngestInboundMessageAsync</c>). A deal whose
    /// linked contact carries this source is treated as "originated from a
    /// Facebook Messenger lead" — such deals default to a +1 month close date.
    /// </summary>
    public const string MessengerSourceName = "Facebook / Messenger";
}
