using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Domain.Areas;

public enum AreaKind
{
    Reserve,
    Route,
    City,
    Facility,
    Other,
}

public sealed class MonitoredArea
{
    public const int MaxNameLength = 200;

    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public AreaKind Kind { get; private set; }
    public double CenterLatitude { get; private set; }
    public double CenterLongitude { get; private set; }
    public double RadiusKm { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public DateTime? UpdatedAt { get; private set; }

    public GeoRadius Region => new(new GeoCoordinate(CenterLatitude, CenterLongitude), RadiusKm);

    private MonitoredArea() { }

    public static MonitoredArea Create(string name, AreaKind kind, GeoRadius region, DateTime now)
    {
        var area = new MonitoredArea { Id = Guid.CreateVersion7(), CreatedAt = now };
        area.ApplyChanges(name, kind, region);
        return area;
    }

    /// <summary>Altera nome, tipo e região. Devolve true quando a região muda, o que exige reavaliar os impactos.</summary>
    public bool Update(string name, AreaKind kind, GeoRadius region, DateTime now)
    {
        var regionChanged = region != Region;
        ApplyChanges(name, kind, region);
        UpdatedAt = now;
        return regionChanged;
    }

    private void ApplyChanges(string name, AreaKind kind, GeoRadius region)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("O nome da área é obrigatório.");

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
            throw new DomainException($"O nome da área deve ter até {MaxNameLength} caracteres.");
        if (!Enum.IsDefined(kind))
            throw new DomainException($"Tipo de área inválido: {kind}.");

        Name = trimmedName;
        Kind = kind;
        CenterLatitude = region.Center.Latitude;
        CenterLongitude = region.Center.Longitude;
        RadiusKm = region.RadiusKm;
    }
}
