using MobileCRM.DTOs.Trading;

namespace MobileCRM.Services.Trading;

/// <summary>
/// The return leg of the General Trading ERP bridge: reads back the status of sales
/// orders the CRM pushed, and when one reaches "approved or beyond" notifies the deal
/// owner so a human can close the deal as Won.
///
/// <para><b>This service never changes a deal's Status.</b> That is the whole point of
/// the notify-and-confirm design (Ken, 2026-09-01) — flipping deals to Won from a
/// background worker would fire Convert-to-Dispatch gating, every dashboard WonValue
/// aggregate, and the terminal-status guards, all without a human in the loop. The
/// confirmation goes through the existing POST /api/opportunities/{id}/status.</para>
///
/// See TRADING_SO_STATUS_HANDOFF.md.
/// </summary>
public interface ITradingSoStatusService
{
    /// <summary>Sweeps every org with an active GENTRADE connection. Used by the
    /// background worker; a failure in one org does not abort the others.</summary>
    Task<TradingSoSyncResult> SyncAllAsync(CancellationToken ct);

    /// <summary>Sweeps a single org. Also exposed on-demand via
    /// POST /api/trading/sync-so-status so this is testable without waiting on the
    /// timer. No-ops (returns zeroes) when the org has no active connection.</summary>
    Task<TradingSoSyncResult> SyncOrgAsync(int organizationId, CancellationToken ct);
}
