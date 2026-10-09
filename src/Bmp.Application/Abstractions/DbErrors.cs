using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Abstractions;

/// <summary>Reads the database's answer to a failed save without tying the Application layer to a provider package.</summary>
public static class DbErrors
{
    /// <summary>SQL Server 2601 (unique index) and 2627 (unique constraint): a unique index refused the row. Handlers turn it into the business rule it guards.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var number = exception.InnerException?.GetType().GetProperty("Number")?.GetValue(exception.InnerException);
        return number is 2601 or 2627;
    }
}
