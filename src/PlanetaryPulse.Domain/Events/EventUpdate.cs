namespace PlanetaryPulse.Domain.Events;

public enum EventUpdateKind
{
    Created,
    DetailsChanged,
    GeometryAdded,
    GeometryChanged,
    MagnitudeChanged,
    Closed,
    Reopened,
}

/// <summary>Entrada do histórico de atualizações de um evento.</summary>
public sealed class EventUpdate
{
    public long Id { get; private set; }
    public string EventId { get; private set; } = null!;
    public DateTime RecordedAt { get; private set; }
    public EventUpdateKind Kind { get; private set; }
    public string Description { get; private set; } = null!;

    private EventUpdate() { }

    internal EventUpdate(string eventId, DateTime recordedAt, EventUpdateKind kind, string description)
    {
        EventId = eventId;
        RecordedAt = recordedAt;
        Kind = kind;
        Description = description;
    }
}
