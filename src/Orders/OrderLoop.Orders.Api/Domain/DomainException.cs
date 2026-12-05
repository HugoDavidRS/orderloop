namespace OrderLoop.Orders.Domain;

/// <summary>Regla de negocio violada al construir o modificar un pedido.</summary>
public sealed class DomainException(string message) : Exception(message);
