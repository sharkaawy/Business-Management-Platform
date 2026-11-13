namespace Bmp.Contracts;

// Request and envelope shapes of the public API (v1). Plain data only, so the MAUI app can reference this project without the Application layer (AR-3).

/// <summary>Sign in with email and password. <see cref="BusinessId"/> picks the business to work in; without it the user's last one is used.</summary>
public sealed record SignInRequest(string Email, string Password, Guid? BusinessId = null)
{
    public override string ToString() => $"SignInRequest({Email})"; // never print the password
}

/// <summary>Swap a refresh token for the next pair. Each refresh token works once. <see cref="BusinessId"/> switches the business after a membership check.</summary>
public sealed record RefreshRequest(string RefreshToken, Guid? BusinessId = null)
{
    public override string ToString() => "RefreshRequest"; // never print the token
}

public sealed record LogoutRequest(string RefreshToken)
{
    public override string ToString() => "LogoutRequest";
}

public sealed record TokenResponse(string AccessToken, DateTime AccessTokenExpiresAtUtc, string RefreshToken, DateTime RefreshTokenExpiresAtUtc, Guid? BusinessId)
{
    public override string ToString() => "TokenResponse";
}

/// <summary>One page of a list. Lists take <c>page</c> (from 1) and <c>pageSize</c> (default 25, at most 100).</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages, bool HasNext);

public sealed record CreatedResponse(Guid Id);

public sealed record SalesInvoiceLineRequest(
    Guid? ProductId, string? Description, Guid? UnitId, decimal Quantity, decimal? UnitPrice = null, decimal DiscountAmount = 0m, Guid? TaxId = null, Guid? WarehouseId = null,
    Guid? TaxExemptionReasonId = null);

public sealed record CreateSalesInvoiceRequest(
    Guid BranchId, Guid CustomerId, IReadOnlyList<SalesInvoiceLineRequest> Lines, DateOnly? InvoiceDate = null, DateOnly? DueDate = null, Guid? WarehouseId = null, string? Notes = null);

public sealed record AllocationRequest(Guid InvoiceId, decimal Amount);

/// <summary>Money in from a customer. <see cref="Method"/> is Cash, Bank, Card, Cheque or Other.</summary>
public sealed record ReceivePaymentRequest(
    Guid CustomerId, Guid BranchId, Guid FinancialAccountId, string Method, decimal Amount, DateOnly? PaymentDate = null, string? Reference = null,
    string? ChequeNumber = null, DateOnly? ChequeDueDate = null, string? Notes = null, IReadOnlyList<AllocationRequest>? Allocations = null);

/// <summary>Money out to a supplier.</summary>
public sealed record DisbursePaymentRequest(
    Guid SupplierId, Guid BranchId, Guid FinancialAccountId, string Method, decimal Amount, DateOnly? PaymentDate = null, string? Reference = null,
    string? ChequeNumber = null, DateOnly? ChequeDueDate = null, string? Notes = null, IReadOnlyList<AllocationRequest>? Allocations = null);
