using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Domain.Events;

/// <summary>
/// Agregado de evento natural, identificado pelo mesmo id da EONET (ex.: "EONET_6123").
/// Guarda a posição e a caixa da geometria mais recente em colunas próprias
/// para que os filtros por proximidade usem índices antes do cálculo de Haversine.
/// </summary>
public sealed class NaturalEvent
{
    private readonly List<EventGeometry> _geometries = [];
    private readonly List<EventUpdate> _history = [];

    public string Id { get; private set; } = null!;
    public string Title { get; private set; } = null!;
    public string? Description { get; private set; }
    public string? Link { get; private set; }
    public EventCategory Category { get; private set; } = null!;
    public string SourceCategoryId { get; private set; } = null!;
    public EventStatus Status { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public IReadOnlyList<EventSource> Sources { get; private set; } = [];

    public DateTime FirstObservedAt { get; private set; }
    public DateTime LastObservedAt { get; private set; }
    public double LatestLatitude { get; private set; }
    public double LatestLongitude { get; private set; }
    public double? LatestMagnitudeValue { get; private set; }
    public string? LatestMagnitudeUnit { get; private set; }

    public double MinLatitude { get; private set; }
    public double MinLongitude { get; private set; }
    public double MaxLatitude { get; private set; }
    public double MaxLongitude { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyList<EventGeometry> Geometries => _geometries;
    public IReadOnlyList<EventUpdate> History => _history;

    public GeoCoordinate LatestPosition => new(LatestLatitude, LatestLongitude);

    public EventGeometry LatestGeometry => _geometries.MaxBy(geometry => geometry.ObservedAt)
        ?? throw new DomainException($"Evento {Id} sem geometria.");

    private NaturalEvent() { }

    public static NaturalEvent Create(EventSnapshot snapshot, DateTime now)
    {
        Validate(snapshot);
        var naturalEvent = new NaturalEvent { Id = snapshot.Id, CreatedAt = now };
        naturalEvent.ApplyDetails(snapshot);
        foreach (var geometry in snapshot.Geometries)
            naturalEvent._geometries.Add(new EventGeometry(naturalEvent.Id, geometry));

        naturalEvent.Status = snapshot.ClosedAt is null ? EventStatus.Open : EventStatus.Closed;
        naturalEvent.ClosedAt = snapshot.ClosedAt;
        naturalEvent.RefreshLatestGeometryColumns();
        naturalEvent.UpdatedAt = now;
        naturalEvent.Record(now, EventUpdateKind.Created, $"Evento registrado com {snapshot.Geometries.Count} geometria(s).");
        if (naturalEvent.Status == EventStatus.Closed)
            naturalEvent.Record(now, EventUpdateKind.Closed, $"Evento já encerrado em {snapshot.ClosedAt:O}.");

        return naturalEvent;
    }

    /// <summary>Aplica um novo snapshot da fonte e devolve o que mudou, registrando cada mudança no histórico.</summary>
    public EventChanges Apply(EventSnapshot snapshot, DateTime now)
    {
        Validate(snapshot);
        if (snapshot.Id != Id) throw new DomainException("Snapshot pertence a outro evento.");

        var changes = EventChanges.None;

        if (HasDifferentDetails(snapshot))
        {
            ApplyDetails(snapshot);
            changes |= EventChanges.DetailsChanged;
            Record(now, EventUpdateKind.DetailsChanged, "Título, descrição, categoria ou fontes atualizados.");
        }

        var previousMagnitude = (Value: LatestMagnitudeValue, Unit: LatestMagnitudeUnit);
        if (MergeGeometries(snapshot.Geometries, now))
        {
            changes |= EventChanges.GeometryChanged;
            RefreshLatestGeometryColumns();

            if ((LatestMagnitudeValue, LatestMagnitudeUnit) != previousMagnitude)
            {
                changes |= EventChanges.MagnitudeChanged;
                var previousText = FormatMagnitude(previousMagnitude.Value, previousMagnitude.Unit);
                var currentText = FormatMagnitude(LatestMagnitudeValue, LatestMagnitudeUnit);
                Record(now, EventUpdateKind.MagnitudeChanged, $"Magnitude: {previousText} → {currentText}.");
            }
        }

        if (snapshot.ClosedAt is not null && Status == EventStatus.Open)
        {
            Status = EventStatus.Closed;
            ClosedAt = snapshot.ClosedAt;
            changes |= EventChanges.Closed;
            Record(now, EventUpdateKind.Closed, $"Evento encerrado em {snapshot.ClosedAt:O}.");
        }
        else if (snapshot.ClosedAt is null && Status == EventStatus.Closed)
        {
            Status = EventStatus.Open;
            ClosedAt = null;
            changes |= EventChanges.Reopened;
            Record(now, EventUpdateKind.Reopened, "Evento reaberto pela fonte.");
        }

        if (changes != EventChanges.None)
            UpdatedAt = now;
        return changes;
    }

    private bool HasDifferentDetails(EventSnapshot snapshot) =>
        snapshot.Title.Trim() != Title ||
        NormalizeText(snapshot.Description) != Description ||
        snapshot.Category != Category ||
        snapshot.Link != Link ||
        !snapshot.Sources.SequenceEqual(Sources);

    private bool MergeGeometries(IReadOnlyList<GeometrySnapshot> incomingGeometries, DateTime now)
    {
        var anyChange = false;
        foreach (var incoming in incomingGeometries)
        {
            var observedAt = DateTime.SpecifyKind(incoming.ObservedAt, DateTimeKind.Utc);
            var existing = _geometries.FirstOrDefault(geometry => geometry.ObservedAt == observedAt);

            if (existing is null)
            {
                _geometries.Add(new EventGeometry(Id, incoming));
                Record(now, EventUpdateKind.GeometryAdded, $"Nova geometria ({incoming.Shape.Kind}) observada em {observedAt:O}.");
                anyChange = true;
            }
            else if (!existing.SameAs(incoming))
            {
                existing.ReplaceWith(incoming);
                Record(now, EventUpdateKind.GeometryChanged, $"Geometria de {observedAt:O} revisada pela fonte.");
                anyChange = true;
            }
        }

        return anyChange;
    }

    private void ApplyDetails(EventSnapshot snapshot)
    {
        Title = snapshot.Title.Trim();
        Description = NormalizeText(snapshot.Description);
        Link = snapshot.Link;
        Category = snapshot.Category;
        SourceCategoryId = snapshot.SourceCategoryId;
        Sources = snapshot.Sources.ToArray();
    }

    private void RefreshLatestGeometryColumns()
    {
        var ordered = _geometries.OrderBy(geometry => geometry.ObservedAt).ToList();
        var latest = ordered[^1];
        FirstObservedAt = ordered[0].ObservedAt;
        LastObservedAt = latest.ObservedAt;

        var position = latest.Shape.Representative;
        LatestLatitude = position.Latitude;
        LatestLongitude = position.Longitude;
        LatestMagnitudeValue = latest.MagnitudeValue;
        LatestMagnitudeUnit = latest.MagnitudeUnit;

        var boundingBox = latest.Shape.BoundingBox;
        MinLatitude = boundingBox.MinLatitude;
        MinLongitude = boundingBox.MinLongitude;
        MaxLatitude = boundingBox.MaxLatitude;
        MaxLongitude = boundingBox.MaxLongitude;
    }

    private void Record(DateTime now, EventUpdateKind kind, string description) =>
        _history.Add(new EventUpdate(Id, now, kind, description));

    private static string? NormalizeText(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string FormatMagnitude(double? value, string? unit) => value is null ? "n/d" : $"{value} {unit}".Trim();

    private static void Validate(EventSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Id))
            throw new DomainException("Evento sem id.");
        if (string.IsNullOrWhiteSpace(snapshot.Title))
            throw new DomainException($"Evento {snapshot.Id} sem título.");
        if (snapshot.Geometries.Count == 0)
            throw new DomainException($"Evento {snapshot.Id} sem geometria.");
    }
}
