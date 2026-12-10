using Microsoft.Extensions.Configuration;
using Npgsql;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Tests.Infrastructure;

public class DatabaseSettingsTests
{
    private static DatabaseSettings Resolve(params (string Key, string? Value)[] values) =>
        DatabaseSettings.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build());

    [Fact]
    public void Sem_configuracao_usa_sqlite_local()
    {
        var s = Resolve();
        Assert.Equal(DatabaseProvider.Sqlite, s.Provider);
        Assert.Contains("planetary-pulse.db", s.ConnectionString);
    }

    [Fact]
    public void Database_url_no_formato_uri_vira_postgres_com_ssl()
    {
        var s = Resolve(("DATABASE_URL", "postgresql://pulse_owner:p%40ss@ep-cool-123.sa-east-1.aws.neon.tech/pulse?sslmode=require&channel_binding=require"));

        Assert.Equal(DatabaseProvider.Postgres, s.Provider);
        var b = new NpgsqlConnectionStringBuilder(s.ConnectionString);
        Assert.Equal("ep-cool-123.sa-east-1.aws.neon.tech", b.Host);
        Assert.Equal(5432, b.Port);
        Assert.Equal("pulse", b.Database);
        Assert.Equal("pulse_owner", b.Username);
        Assert.Equal("p@ss", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
    }

    [Fact]
    public void Connection_string_explicita_tem_prioridade()
    {
        var s = Resolve(("Database:Provider", "Postgres"), ("ConnectionStrings:Pulse", "Host=db;Database=x"), ("DATABASE_URL", "postgresql://a:b@c/d"));
        Assert.Equal("Host=db;Database=x", s.ConnectionString);
    }

    [Fact]
    public void Postgres_sem_connection_string_falha_com_mensagem_clara() =>
        Assert.Throws<InvalidOperationException>(() => Resolve(("Database:Provider", "Postgres")));
}
