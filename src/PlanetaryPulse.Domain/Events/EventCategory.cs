namespace PlanetaryPulse.Domain.Events;

/// <summary>
/// Categoria normalizada de evento natural. A EONET tem ~13 categorias com ids próprios;
/// aqui elas são agrupadas num vocabulário estável usado pela API e pelos filtros.
/// </summary>
public sealed record EventCategory
{
    public string Code { get; }
    public string Name { get; }

    private EventCategory(string code, string name)
    {
        Code = code;
        Name = name;
    }

    public static readonly EventCategory Wildfires = new("wildfires", "Incêndios florestais");
    public static readonly EventCategory Volcanoes = new("volcanoes", "Vulcões");
    public static readonly EventCategory SevereStorms = new("severe-storms", "Tempestades severas");
    public static readonly EventCategory IceAndSnow = new("ice-snow", "Gelo e neve");
    public static readonly EventCategory Floods = new("floods", "Inundações");
    public static readonly EventCategory Earthquakes = new("earthquakes", "Terremotos");
    public static readonly EventCategory Drought = new("drought", "Secas");
    public static readonly EventCategory Landslides = new("landslides", "Deslizamentos");
    public static readonly EventCategory DustAndHaze = new("dust-haze", "Poeira e névoa seca");
    public static readonly EventCategory TemperatureExtremes = new("temperature-extremes", "Temperaturas extremas");
    public static readonly EventCategory WaterColor = new("water-color", "Alteração da cor da água");
    public static readonly EventCategory Manmade = new("manmade", "Origem humana");
    public static readonly EventCategory Other = new("other", "Outros");

    public static IReadOnlyList<EventCategory> All { get; } =
    [
        Wildfires, Volcanoes, SevereStorms, IceAndSnow, Floods, Earthquakes, Drought,
        Landslides, DustAndHaze, TemperatureExtremes, WaterColor, Manmade, Other,
    ];

    private static readonly Dictionary<string, EventCategory> ByCode =
        All.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, EventCategory> ByEonetId = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wildfires"] = Wildfires,
        ["volcanoes"] = Volcanoes,
        ["severeStorms"] = SevereStorms,
        ["seaLakeIce"] = IceAndSnow,
        ["snow"] = IceAndSnow,
        ["floods"] = Floods,
        ["earthquakes"] = Earthquakes,
        ["drought"] = Drought,
        ["landslides"] = Landslides,
        ["dustHaze"] = DustAndHaze,
        ["tempExtremes"] = TemperatureExtremes,
        ["waterColor"] = WaterColor,
        ["manmade"] = Manmade,
    };

    /// <summary>Converte o id de categoria da EONET (ex.: "severeStorms"); desconhecidos viram <see cref="Other"/>.</summary>
    public static EventCategory FromEonetId(string? eonetId) =>
        eonetId is not null && ByEonetId.TryGetValue(eonetId, out var category) ? category : Other;

    public static bool TryFromCode(string? code, out EventCategory category)
    {
        if (code is not null && ByCode.TryGetValue(code.Trim(), out var found))
        {
            category = found;
            return true;
        }

        category = Other;
        return false;
    }

    public static EventCategory FromCode(string code) =>
        TryFromCode(code, out var category) ? category : throw new DomainException($"Categoria desconhecida: '{code}'.");

    public override string ToString() => Code;
}
