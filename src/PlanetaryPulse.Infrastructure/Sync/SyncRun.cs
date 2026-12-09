namespace PlanetaryPulse.Infrastructure.Sync;

public enum SyncRunStatus
{
    Running,
    Succeeded,
    Failed,
}

/// <summary>Registro de um ciclo de sincronização (auditoria e endpoint de status).</summary>
public sealed class SyncRun
{
    public long Id { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public SyncRunStatus Status { get; set; }
    public int Fetched { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Rejected { get; set; }
    public int ImpactsMatched { get; set; }
    public int ImpactsResolved { get; set; }
    public string? Error { get; set; }
}
