using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Domain.Events;

/// <summary>Uma observação geométrica do evento num instante (a EONET envia uma série delas).</summary>
public sealed class EventGeometry
{
    public long Id { get; private set; }
    public string EventId { get; private set; } = null!;
    public DateTime ObservedAt { get; private set; }
    public GeoShape Shape { get; private set; } = null!;
    public double? MagnitudeValue { get; private set; }
    public string? MagnitudeUnit { get; private set; }

    private EventGeometry() { }

    internal EventGeometry(string eventId, GeometrySnapshot snapshot)
    {
        EventId = eventId;
        ObservedAt = DateTime.SpecifyKind(snapshot.ObservedAt, DateTimeKind.Utc);
        Shape = snapshot.Shape;
        MagnitudeValue = snapshot.MagnitudeValue;
        MagnitudeUnit = snapshot.MagnitudeUnit;
    }

    internal bool SameAs(GeometrySnapshot snapshot) =>
        Shape.SameGeometryAs(snapshot.Shape) &&
        MagnitudeValue == snapshot.MagnitudeValue &&
        MagnitudeUnit == snapshot.MagnitudeUnit;

    internal void ReplaceWith(GeometrySnapshot snapshot)
    {
        Shape = snapshot.Shape;
        MagnitudeValue = snapshot.MagnitudeValue;
        MagnitudeUnit = snapshot.MagnitudeUnit;
    }
}
