namespace PlanetaryPulse.Infrastructure.Sync;

/// <summary>
/// Serializa as escritas de correspondências (sync × cadastro de área) dentro do processo,
/// evitando corrida no índice único (AreaId, EventId). Com várias instâncias, trocar por lock distribuído.
/// </summary>
public sealed class WriteGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct);
        return new Releaser(_semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) semaphore.Release();
        }
    }
}
