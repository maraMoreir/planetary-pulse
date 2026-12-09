namespace PlanetaryPulse.Infrastructure.Caching;

/// <summary>Tags do HybridCache. Invalidar uma tag derruba todas as entradas associadas (L1 e L2).</summary>
public static class CacheTags
{
    public const string Events = "events";
    public const string Catalog = "catalog";
    public const string Areas = "areas";
    public const string Impacts = "impacts";

    public static readonly string[] AfterSync = [Events, Catalog, Impacts];
}
