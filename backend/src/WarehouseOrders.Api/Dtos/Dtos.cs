using FluentValidation;
using WarehouseOrders.Api.Domain;

namespace WarehouseOrders.Api.Dtos;

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public record LoginRequest(string Email, string Password);
public record RegisterRequest(string Email, string FullName, string Password, UserRole Role);
public record AuthResponse(string Token, string Email, string FullName, string Role, DateTime ExpiresAtUtc);
public record UserDto(int Id, string Email, string FullName, string Role, bool IsActive);

public record ProductDto(int Id, string Sku, string Name, string Category, string Unit,
    decimal UnitPrice, int StockQuantity, int ReorderLevel, bool IsLowStock, bool IsActive);

public record CreateProductRequest(string Sku, string Name, string Category, string? Unit,
    decimal UnitPrice, int InitialStock, int ReorderLevel);

public record UpdateProductRequest(string Name, string Category, string? Unit,
    decimal UnitPrice, int ReorderLevel, bool IsActive);

public record StockMovementRequest(MovementType Type, int QuantityDelta, string Reason);
public record StockMovementDto(int Id, int ProductId, string ProductSku, string Type,
    int QuantityDelta, int ResultingStock, string Reason, string CreatedBy, DateTime CreatedAtUtc);

public record CreateOrderItemRequest(int ProductId, int Quantity);
public record CreateOrderRequest(string CustomerName, List<CreateOrderItemRequest> Items);
public record OrderItemDto(int ProductId, string ProductSku, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);
public record OrderHistoryDto(string? FromStatus, string ToStatus, string ChangedBy, string? Note, DateTime CreatedAtUtc);
public record OrderDto(int Id, string OrderNumber, string CustomerName, string Status, decimal TotalAmount,
    string CreatedBy, DateTime CreatedAtUtc, DateTime UpdatedAtUtc,
    IReadOnlyList<OrderItemDto> Items, IReadOnlyList<OrderHistoryDto> History,
    IReadOnlyList<string> NextStatuses);
public record ChangeOrderStatusRequest(OrderStatus ToStatus, string? Note);

public record DashboardStatsDto(int TotalProducts, int LowStockProducts, int TotalOrders,
    int PendingOrders, int OrdersInProgress, decimal InventoryValue, decimal OpenOrdersValue);

public class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MinimumLength(6);
    }
}

public class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(x => x.Sku).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(100);
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.InitialStock).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0);
    }
}

public class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.CustomerName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Items).NotEmpty().WithMessage("An order needs at least one item.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ProductId).GreaterThan(0);
            item.RuleFor(i => i.Quantity).GreaterThan(0);
        });
    }
}

public class StockMovementRequestValidator : AbstractValidator<StockMovementRequest>
{
    public StockMovementRequestValidator()
    {
        RuleFor(x => x.QuantityDelta).NotEqual(0).WithMessage("QuantityDelta must not be zero.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
    }
}
