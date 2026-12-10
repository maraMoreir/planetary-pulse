using Microsoft.Extensions.Configuration;
using Npgsql;

namespace PlanetaryPulse.Infrastructure.Persistence;

public enum DatabaseProvider
{
    Sqlite,
    Postgres,
}

public sealed record DatabaseSettings(DatabaseProvider Provider, string ConnectionString)
{
    /// <summary>
    /// Lê <c>Database:Provider</c> e a connection string. <c>DATABASE_URL</c> (Neon, Render) tem prioridade
    /// sobre <c>ConnectionStrings:Pulse</c> e pode vir no formato URI <c>postgresql://usuario:senha@host/banco</c>.
    /// </summary>
    public static DatabaseSettings FromConfiguration(IConfiguration configuration)
    {
        var databaseUrl = configuration["DATABASE_URL"];
        var connectionString = string.IsNullOrWhiteSpace(databaseUrl) ? configuration.GetConnectionString("Pulse") : databaseUrl;

        var providerSetting = configuration["Database:Provider"];
        var looksLikePostgresUri = connectionString is not null &&
            (connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
             connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase));

        var provider = (providerSetting?.ToLowerInvariant(), looksLikePostgresUri) switch
        {
            ("postgres" or "postgresql", _) or (null, true) => DatabaseProvider.Postgres,
            ("sqlite" or null, _) => DatabaseProvider.Sqlite,
            _ => throw new InvalidOperationException($"Database:Provider desconhecido: '{providerSetting}'. Use Sqlite ou Postgres."),
        };

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (provider == DatabaseProvider.Postgres)
                throw new InvalidOperationException("Informe ConnectionStrings:Pulse ou DATABASE_URL para o PostgreSQL.");
            connectionString = DefaultSqliteConnectionString;
        }

        return new DatabaseSettings(provider, looksLikePostgresUri ? FromUri(connectionString) : connectionString);
    }

    private const string DefaultSqliteConnectionString = "Data Source=planetary-pulse.db";
    private const int DefaultPostgresPort = 5432;

    internal static string FromUri(string uri)
    {
        var databaseUri = new Uri(uri);
        var userInfo = databaseUri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = databaseUri.Host,
            Port = databaseUri.IsDefaultPort || databaseUri.Port <= 0 ? DefaultPostgresPort : databaseUri.Port,
            Database = Uri.UnescapeDataString(databaseUri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };

        foreach (var queryParameter in databaseUri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var keyAndValue = queryParameter.Split('=', 2);
            var key = Uri.UnescapeDataString(keyAndValue[0]).ToLowerInvariant();
            var value = keyAndValue.Length > 1 ? Uri.UnescapeDataString(keyAndValue[1]) : "";
            switch (key)
            {
                case "sslmode":
                    builder.SslMode = Enum.Parse<SslMode>(value.Replace("-", ""), ignoreCase: true);
                    break;
                case "channel_binding":
                    break;
                default:
                    builder[key] = value;
                    break;
            }
        }

        return builder.ConnectionString;
    }
}
