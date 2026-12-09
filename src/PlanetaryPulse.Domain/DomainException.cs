namespace PlanetaryPulse.Domain;

/// <summary>Violação de uma regra/invariante do domínio.</summary>
public sealed class DomainException(string message) : Exception(message);
