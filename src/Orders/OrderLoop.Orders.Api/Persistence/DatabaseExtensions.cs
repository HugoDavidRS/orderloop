using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace OrderLoop.Orders.Persistence;

internal static class DatabaseExtensions
{
    /// <summary>Código SQLSTATE de PostgreSQL para violación de índice único.</summary>
    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
