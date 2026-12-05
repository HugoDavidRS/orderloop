namespace OrderLoop.Orders.Domain;

public enum OrderStatus
{
    /// <summary>Recibido; esperando la reserva de inventario.</summary>
    Pending,

    /// <summary>Inventario apartado; esperando el cobro.</summary>
    StockReserved,

    /// <summary>Cobrado. Estado final.</summary>
    Confirmed,

    /// <summary>Sin existencias o pago rechazado. Estado final.</summary>
    Rejected,
}
