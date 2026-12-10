using Microsoft.Extensions.Configuration;
using Npgsql;

namespace PlanetaryPulse.Infrastructure.Persistence;

public enum DatabaseProvider
{
    Sqlite,
    Postgres,
}

/// <summary>Provedor e connection string resolvidos a partir da configuração.</summary>
public sealed record DatabaseSettings(DatabaseProvider Provider, string ConnectionString)
{
    /// <summary>
    /// Lê <c>Database:Provider</c> e <c>DATABASE_URL</c> (se houver) ou <c>ConnectionStrings:Pulse</c>. <c>DATABASE_URL</c> pode vir no formato
    /// URI (<c>postgresql://usuario:senha@host/banco?sslmode=require</c>), que é o que Neon, Render e afins fornecem.
    /// </summary>
    public static DatabaseSettings FromConfiguration(IConfiguration configuration)
    {
        // DATABASE_URL vem do ambiente de hospedagem (Neon, Render…) e tem prioridade sobre o appsettings,
        // que traz a connection string SQLite de desenvolvimento.
        var databaseUrl = configuration["DATABASE_URL"];
        var raw = string.IsNullOrWhiteSpace(databaseUrl) ? configuration.GetConnectionString("Pulse") : databaseUrl;

        var providerSetting = configuration["Database:Provider"];
        var looksLikePostgresUri = raw is not null &&
            (raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase));

        var provider = (providerSetting?.ToLowerInvariant(), looksLikePostgresUri) switch
        {
            ("postgres" or "postgresql", _) or (null, true) => DatabaseProvider.Postgres,
            ("sqlite" or null, _) => DatabaseProvider.Sqlite,
            _ => throw new InvalidOperationException($"Database:Provider desconhecido: '{providerSetting}'. Use Sqlite ou Postgres."),
        };

        if (string.IsNullOrWhiteSpace(raw))
        {
            if (provider == DatabaseProvider.Postgres) throw new InvalidOperationException("Informe ConnectionStrings:Pulse ou DATABASE_URL para o PostgreSQL.");
            raw = "Data Source=planetary-pulse.db";
        }

        return new DatabaseSettings(provider, looksLikePostgresUri ? FromUri(raw) : raw);
    }

    internal static string FromUri(string uri)
    {
        var u = new Uri(uri);
        var userInfo = u.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = u.Host,
            Port = u.IsDefaultPort || u.Port <= 0 ? 5432 : u.Port,
            Database = Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };

        foreach (var pair in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]).ToLowerInvariant();
            var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            switch (key)
            {
                case "sslmode": builder.SslMode = Enum.Parse<SslMode>(value.Replace("-", ""), ignoreCase: true); break;
                case "channel_binding": break; // parâmetro do libpq que o Npgsql não usa
                default: builder[key] = value; break;
            }
        }

        return builder.ConnectionString;
    }
}
