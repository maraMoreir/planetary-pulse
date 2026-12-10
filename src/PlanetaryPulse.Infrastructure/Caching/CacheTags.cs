namespace PlanetaryPulse.Infrastructure.Caching;

public static class CacheTags
{
    public const string Events = "events";
    public const string Catalog = "catalog";
    public const string Areas = "areas";
    public const string Impacts = "impacts";

    public static readonly string[] AfterSync = [Events, Catalog, Impacts];
}
