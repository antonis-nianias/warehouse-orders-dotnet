namespace WarehouseOrders.Api.Services;

/// <summary>Domain error that maps to a clean HTTP response in the exception middleware.</summary>
public class DomainException : Exception
{
    public int StatusCode { get; }
    public DomainException(string message, int statusCode = 400) : base(message) => StatusCode = statusCode;
}
