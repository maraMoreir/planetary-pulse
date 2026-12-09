using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Domain.Events;

/// <summary>
/// Evento natural (agregado). O id é o mesmo da EONET (ex.: "EONET_6123").
/// Mantém colunas desnormalizadas da geometria mais recente (ponto representativo e caixa)
/// para que filtros por proximidade usem índices comuns antes do Haversine.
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

    public EventGeometry LatestGeometry => _geometries.MaxBy(g => g.ObservedAt)
        ?? throw new DomainException($"Evento {Id} sem geometria.");

    private NaturalEvent() { }

    public static NaturalEvent Create(EventSnapshot snapshot, DateTime now)
    {
        Validate(snapshot);
        var e = new NaturalEvent { Id = snapshot.Id, CreatedAt = now };
        e.ApplyDetails(snapshot);
        foreach (var g in snapshot.Geometries) e._geometries.Add(new EventGeometry(e.Id, g));
        e.Status = snapshot.ClosedAt is null ? EventStatus.Open : EventStatus.Closed;
        e.ClosedAt = snapshot.ClosedAt;
        e.RefreshDerived();
        e.UpdatedAt = now;
        e.Record(now, EventUpdateKind.Created, $"Evento registrado com {snapshot.Geometries.Count} geometria(s).");
        if (e.Status == EventStatus.Closed)
            e.Record(now, EventUpdateKind.Closed, $"Evento já encerrado em {snapshot.ClosedAt:O}.");
        return e;
    }

    /// <summary>Aplica um novo snapshot da fonte e devolve o que mudou (também registrado no histórico).</summary>
    public EventChanges Apply(EventSnapshot snapshot, DateTime now)
    {
        Validate(snapshot);
        if (snapshot.Id != Id) throw new DomainException("Snapshot pertence a outro evento.");

        var changes = EventChanges.None;

        if (snapshot.Title.Trim() != Title || NormalizeText(snapshot.Description) != Description || snapshot.Category != Category ||
            snapshot.Link != Link || !snapshot.Sources.SequenceEqual(Sources))
        {
            ApplyDetails(snapshot);
            changes |= EventChanges.DetailsChanged;
            Record(now, EventUpdateKind.DetailsChanged, "Título, descrição, categoria ou fontes atualizados.");
        }

        var previousMagnitude = (LatestMagnitudeValue, LatestMagnitudeUnit);
        foreach (var g in snapshot.Geometries)
        {
            var observedAt = DateTime.SpecifyKind(g.ObservedAt, DateTimeKind.Utc);
            var existing = _geometries.FirstOrDefault(x => x.ObservedAt == observedAt);
            if (existing is null)
            {
                _geometries.Add(new EventGeometry(Id, g));
                changes |= EventChanges.GeometryChanged;
                Record(now, EventUpdateKind.GeometryAdded, $"Nova geometria ({g.Shape.Kind}) observada em {observedAt:O}.");
            }
            else if (!existing.SameAs(g))
            {
                existing.ReplaceWith(g);
                changes |= EventChanges.GeometryChanged;
                Record(now, EventUpdateKind.GeometryChanged, $"Geometria de {observedAt:O} revisada pela fonte.");
            }
        }

        if ((changes & EventChanges.GeometryChanged) != 0)
        {
            RefreshDerived();
            if ((LatestMagnitudeValue, LatestMagnitudeUnit) != previousMagnitude)
            {
                changes |= EventChanges.MagnitudeChanged;
                Record(now, EventUpdateKind.MagnitudeChanged,
                    $"Magnitude: {Format(previousMagnitude.LatestMagnitudeValue, previousMagnitude.LatestMagnitudeUnit)} → {Format(LatestMagnitudeValue, LatestMagnitudeUnit)}.");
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

        if (changes != EventChanges.None) UpdatedAt = now;
        return changes;
    }

    private void ApplyDetails(EventSnapshot s)
    {
        Title = s.Title.Trim();
        Description = NormalizeText(s.Description);
        Link = s.Link;
        Category = s.Category;
        SourceCategoryId = s.SourceCategoryId;
        Sources = s.Sources.ToArray();
    }

    private void RefreshDerived()
    {
        var ordered = _geometries.OrderBy(g => g.ObservedAt).ToList();
        var latest = ordered[^1];
        FirstObservedAt = ordered[0].ObservedAt;
        LastObservedAt = latest.ObservedAt;
        var position = latest.Shape.Representative;
        LatestLatitude = position.Latitude;
        LatestLongitude = position.Longitude;
        LatestMagnitudeValue = latest.MagnitudeValue;
        LatestMagnitudeUnit = latest.MagnitudeUnit;

        var box = latest.Shape.BoundingBox;
        MinLatitude = box.MinLatitude;
        MinLongitude = box.MinLongitude;
        MaxLatitude = box.MaxLatitude;
        MaxLongitude = box.MaxLongitude;
    }

    private void Record(DateTime now, EventUpdateKind kind, string description) =>
        _history.Add(new EventUpdate(Id, now, kind, description));

    private static string? NormalizeText(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Format(double? value, string? unit) => value is null ? "n/d" : $"{value} {unit}".Trim();

    private static void Validate(EventSnapshot s)
    {
        if (string.IsNullOrWhiteSpace(s.Id)) throw new DomainException("Evento sem id.");
        if (string.IsNullOrWhiteSpace(s.Title)) throw new DomainException($"Evento {s.Id} sem título.");
        if (s.Geometries.Count == 0) throw new DomainException($"Evento {s.Id} sem geometria.");
    }
}
