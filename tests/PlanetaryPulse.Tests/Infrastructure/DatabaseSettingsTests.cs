using Microsoft.Extensions.Configuration;
using Npgsql;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Tests.Infrastructure;

public class DatabaseSettingsTests
{
    private static DatabaseSettings Resolve(params (string Key, string? Value)[] values) =>
        DatabaseSettings.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(entry => new KeyValuePair<string, string?>(entry.Key, entry.Value)))
            .Build());

    [Fact]
    public void Sem_configuracao_usa_sqlite_local()
    {
        var settings = Resolve();
        Assert.Equal(DatabaseProvider.Sqlite, settings.Provider);
        Assert.Contains("planetary-pulse.db", settings.ConnectionString);
    }

    [Fact]
    public void Database_url_no_formato_uri_vira_postgres_com_ssl()
    {
        var settings = Resolve(("DATABASE_URL", "postgresql://pulse_owner:p%40ss@ep-cool-123.sa-east-1.aws.neon.tech/pulse?sslmode=require&channel_binding=require"));

        Assert.Equal(DatabaseProvider.Postgres, settings.Provider);
        var builder = new NpgsqlConnectionStringBuilder(settings.ConnectionString);
        Assert.Equal("ep-cool-123.sa-east-1.aws.neon.tech", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("pulse", builder.Database);
        Assert.Equal("pulse_owner", builder.Username);
        Assert.Equal("p@ss", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Database_url_tem_prioridade_sobre_a_connection_string_do_appsettings()
    {
        var settings = Resolve(
            ("Database:Provider", "Postgres"),
            ("ConnectionStrings:Pulse", "Data Source=planetary-pulse.db"),
            ("DATABASE_URL", "postgresql://a:b@c/d?sslmode=require"));

        Assert.Equal(DatabaseProvider.Postgres, settings.Provider);
        var builder = new NpgsqlConnectionStringBuilder(settings.ConnectionString);
        Assert.Equal("c", builder.Host);
        Assert.Equal("d", builder.Database);
    }

    [Fact]
    public void Sem_database_url_usa_a_connection_string()
    {
        var settings = Resolve(("Database:Provider", "Postgres"), ("ConnectionStrings:Pulse", "Host=db;Database=x"));
        Assert.Equal("Host=db;Database=x", settings.ConnectionString);
    }

    [Fact]
    public void Postgres_sem_connection_string_falha_com_mensagem_clara() =>
        Assert.Throws<InvalidOperationException>(() => Resolve(("Database:Provider", "Postgres")));
}
