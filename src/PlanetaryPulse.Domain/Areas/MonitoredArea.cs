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

/// <summary>Área de interesse cadastrada (reserva, rota, cidade, instalação...), modelada como centro + raio.</summary>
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

    public GeoRadius Region => new(new GeoCoordinate(CenterLatitude, CenterLongitude), RadiusKm);

    private MonitoredArea() { }

    public static MonitoredArea Create(string name, AreaKind kind, GeoRadius region, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("O nome da área é obrigatório.");
        if (name.Trim().Length > MaxNameLength) throw new DomainException($"O nome da área deve ter até {MaxNameLength} caracteres.");
        if (!Enum.IsDefined(kind)) throw new DomainException($"Tipo de área inválido: {kind}.");

        return new MonitoredArea
        {
            Id = Guid.CreateVersion7(),
            Name = name.Trim(),
            Kind = kind,
            CenterLatitude = region.Center.Latitude,
            CenterLongitude = region.Center.Longitude,
            RadiusKm = region.RadiusKm,
            CreatedAt = now,
        };
    }
}
