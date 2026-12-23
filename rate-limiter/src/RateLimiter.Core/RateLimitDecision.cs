namespace RateLimiter.Core;

/// <summary>El resultado de una verificación del límite.</summary>
/// <param name="Allowed">Si la request puede continuar.</param>
/// <param name="Limit">La cantidad configurada de requests por ventana.</param>
/// <param name="Remaining">Cuántas requests más podría hacer el cliente en este momento.</param>
/// <param name="RetryAfter">Cuánto falta para que se permita una request. Es cero cuando <paramref name="Allowed"/> es verdadero.</param>
public readonly record struct RateLimitDecision(bool Allowed, int Limit, int Remaining, TimeSpan RetryAfter);
