using Npgsql;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Infrastructure.Sync;

/// <summary>
/// Serializa as escritas de correspondências (sync e cadastro de área) para evitar corrida no índice único
/// (AreaId, EventId). Usa um semáforo no processo e, no PostgreSQL, advisory locks que valem entre réplicas.
/// </summary>
public sealed class WriteGate(DatabaseSettings database)
{
    private const long WriteLockKey = 0x504C_5055_4C53_0001;
    private const long SyncLockKey = 0x504C_5055_4C53_0002;

    private readonly SemaphoreSlim _localLock = new(1, 1);

    public async Task<Handle> AcquireAsync(CancellationToken ct)
    {
        await _localLock.WaitAsync(ct);
        try
        {
            var connection = await OpenLockAsync("SELECT pg_advisory_lock(@key)", WriteLockKey, ct);
            return new Handle(_localLock, connection, WriteLockKey);
        }
        catch
        {
            _localLock.Release();
            throw;
        }
    }

    /// <summary>
    /// Tenta virar a líder da sincronização sem esperar, para que só uma réplica consulte a EONET por ciclo.
    /// Devolve null quando outra instância já está sincronizando.
    /// </summary>
    public async Task<Handle?> TryAcquireSyncLeadershipAsync(CancellationToken ct)
    {
        if (database.Provider != DatabaseProvider.Postgres)
            return new Handle(null, null, 0);

        var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
        command.Parameters.AddWithValue("key", SyncLockKey);
        if (await command.ExecuteScalarAsync(ct) is true)
            return new Handle(null, connection, SyncLockKey);

        await connection.DisposeAsync();
        return null;
    }

    private async Task<NpgsqlConnection?> OpenLockAsync(string sql, long key, CancellationToken ct)
    {
        if (database.Provider != DatabaseProvider.Postgres)
            return null;

        var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync(ct);
        return connection;
    }

    public sealed class Handle(SemaphoreSlim? localLock, NpgsqlConnection? connection, long key) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                if (connection is not null)
                {
                    await using (var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection))
                    {
                        command.Parameters.AddWithValue("key", key);
                        await command.ExecuteNonQueryAsync();
                    }

                    await connection.DisposeAsync();
                }
            }
            finally
            {
                localLock?.Release();
            }
        }
    }
}
