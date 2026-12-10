using Npgsql;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Infrastructure.Sync;

/// <summary>
/// Coordena as escritas de correspondências (sync × cadastro/edição de área) para evitar corrida no índice
/// único (AreaId, EventId). Dentro do processo usa um semáforo; no PostgreSQL usa também advisory locks,
/// o que vale entre várias réplicas da API.
/// </summary>
public sealed class WriteGate(DatabaseSettings database)
{
    private const long WriteLockKey = 0x504C_5055_4C53_0001;   // "PLPULS" + 1
    private const long SyncLockKey = 0x504C_5055_4C53_0002;

    private readonly SemaphoreSlim _local = new(1, 1);

    /// <summary>Bloqueia até obter o direito exclusivo de escrita.</summary>
    public async Task<Handle> AcquireAsync(CancellationToken ct)
    {
        await _local.WaitAsync(ct);
        try
        {
            var connection = await OpenLockAsync("SELECT pg_advisory_lock(@key)", WriteLockKey, ct);
            return new Handle(_local, connection, WriteLockKey);
        }
        catch
        {
            _local.Release();
            throw;
        }
    }

    /// <summary>
    /// Tenta virar o "líder" da sincronização sem esperar. Com várias réplicas, só uma consulta a EONET por ciclo;
    /// as outras pulam. Devolve null quando outra instância já está sincronizando.
    /// </summary>
    public async Task<Handle?> TryAcquireSyncLeadershipAsync(CancellationToken ct)
    {
        if (database.Provider != DatabaseProvider.Postgres) return new Handle(null, null, 0);

        var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
        command.Parameters.AddWithValue("key", SyncLockKey);
        if (await command.ExecuteScalarAsync(ct) is true) return new Handle(null, connection, SyncLockKey);

        await connection.DisposeAsync();
        return null;
    }

    private async Task<NpgsqlConnection?> OpenLockAsync(string sql, long key, CancellationToken ct)
    {
        if (database.Provider != DatabaseProvider.Postgres) return null;

        var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync(ct);
        return connection;
    }

    public sealed class Handle(SemaphoreSlim? local, NpgsqlConnection? connection, long key) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try
            {
                if (connection is not null)
                {
                    await using (var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection))
                    {
                        command.Parameters.AddWithValue("key", key);
                        await command.ExecuteNonQueryAsync();
                    }

                    await connection.DisposeAsync(); // fechar a sessão também libera o lock
                }
            }
            finally
            {
                local?.Release();
            }
        }
    }
}
