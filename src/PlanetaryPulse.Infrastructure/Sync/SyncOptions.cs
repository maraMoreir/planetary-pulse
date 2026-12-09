using System.ComponentModel.DataAnnotations;

namespace PlanetaryPulse.Infrastructure.Sync;

public sealed class SyncOptions
{
    public const string Section = "Sync";

    public bool Enabled { get; set; } = true;

    /// <summary>Intervalo entre ciclos.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "1.00:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Quantos dias para trás buscar eventos recém-encerrados.</summary>
    [Range(1, 365)]
    public int ClosedLookbackDays { get; set; } = 30;
}

public sealed class EonetOptions
{
    public const string Section = "Eonet";

    [Required, Url]
    public string BaseUrl { get; set; } = "https://eonet.gsfc.nasa.gov/api/v3/";

    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(30);

    [Range(typeof(TimeSpan), "00:00:05", "00:30:00")]
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromMinutes(3);
}
