namespace MobileCRM.DTOs.ActivityKpis;

public class KpiReportRow
{
    public int KpiId { get; set; }
    public int SalesUserId { get; set; }
    public string SalesUserName { get; set; } = string.Empty;
    public string ActivityType { get; set; } = string.Empty;
    public int Target { get; set; }
    public int Actual { get; set; }
    public int Variance { get; set; }              // Actual - Target
    public double VariancePercent { get; set; }    // (Actual - Target) / Target * 100
    public double AttainmentPercent { get; set; }  // Actual / Target * 100
}

public class KpiReportResponse
{
    public List<KpiReportRow> Rows { get; set; } = new();
    public int TotalTarget { get; set; }
    public int TotalActual { get; set; }
    public int TotalVariance { get; set; }

    /// <summary>UTC instant of the inclusive start of the report window (00:00 Asia/Manila).</summary>
    public DateTime WindowStartUtc { get; set; }
    /// <summary>UTC instant of the exclusive end of the report window (next day 00:00 Asia/Manila).</summary>
    public DateTime WindowEndUtc { get; set; }
    /// <summary>Manila-local year that the window starts in (e.g. 2026).</summary>
    public int WindowYear { get; set; }
    /// <summary>Manila-local month-of-year (1–12) that the window starts in.</summary>
    public int WindowMonth { get; set; }
}
