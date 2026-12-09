namespace PlanetaryPulse.Domain.Events;

[Flags]
public enum EventChanges
{
    None = 0,
    Created = 1,
    DetailsChanged = 2,
    GeometryChanged = 4,
    MagnitudeChanged = 8,
    Closed = 16,
    Reopened = 32,
}

public static class EventChangesExtensions
{
    extension(EventChanges changes)
    {
        /// <summary>Mudanças que exigem reavaliar o cruzamento com as áreas monitoradas.</summary>
        public bool AffectsImpacts =>
            (changes & (EventChanges.Created | EventChanges.GeometryChanged | EventChanges.MagnitudeChanged |
                        EventChanges.Closed | EventChanges.Reopened)) != 0;
    }
}
