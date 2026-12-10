namespace PlanetaryPulse.Api.Endpoints;

public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.OrdinalIgnoreCase);

    public bool Any => _errors.Count > 0;

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var messages))
            _errors[field] = messages = [];

        messages.Add(message);
    }

    public IDictionary<string, string[]> ToDictionary() => 
        _errors.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray());
}
