using Microsoft.EntityFrameworkCore;
using WarehouseOrders.Api.Data;
using WarehouseOrders.Api.Domain;
using WarehouseOrders.Api.Dtos;

namespace WarehouseOrders.Api.Services;

/// <summary>
/// Order workflow rules:
///  - Creating an order does NOT touch stock (status Pending).
///  - Approving deducts stock and writes Outbound movements (fails if any line lacks stock).
///  - Cancelling an Approved/Picking order restocks with Inbound movements.
///  - Every transition is validated against <see cref="OrderWorkflow"/> and audited.
/// </summary>
public class OrderService
{
    private readonly AppDbContext _db;
    public OrderService(AppDbContext db) => _db = db;

    public static OrderDto ToDto(Order o) => new(
        o.Id, o.OrderNumber, o.CustomerName, o.Status.ToString(), o.TotalAmount,
        o.CreatedBy, o.CreatedAtUtc, o.UpdatedAtUtc,
        o.Items.Select(i => new OrderItemDto(
            i.ProductId, i.Product?.Sku ?? string.Empty, i.Product?.Name ?? string.Empty,
            i.Quantity, i.UnitPrice, i.Quantity * i.UnitPrice)).ToList(),
        o.History.OrderBy(h => h.CreatedAtUtc).ThenBy(h => h.Id)
            .Select(h => new OrderHistoryDto(
                h.FromStatus?.ToString(), h.ToStatus.ToString(), h.ChangedBy, h.Note, h.CreatedAtUtc)).ToList(),
        OrderWorkflow.NextStatuses(o.Status).Select(s => s.ToString()).ToList());

    private IQueryable<Order> WithDetails() => _db.Orders
        .Include(o => o.Items).ThenInclude(i => i.Product)
        .Include(o => o.History);

    public async Task<PagedResult<OrderDto>> ListAsync(
        OrderStatus? status, string? search, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = WithDetails().AsNoTracking();
        if (status.HasValue)
            query = query.Where(o => o.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(o => o.CustomerName.ToLower().Contains(term)
                                     || o.OrderNumber.ToLower().Contains(term));
        }

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<OrderDto>(items.Select(ToDto).ToList(), page, pageSize, total);
    }

    public async Task<OrderDto> GetAsync(int id)
    {
        var order = await WithDetails().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new DomainException($"Order {id} was not found.", 404);
        return ToDto(order);
    }

    public async Task<OrderDto> CreateAsync(CreateOrderRequest request, string createdBy)
    {
        // Merge duplicate product lines so stock checks stay correct.
        var lines = request.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(i => i.Quantity) })
            .ToList();

        var productIds = lines.Select(l => l.ProductId).ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var product))
                throw new DomainException($"Product {line.ProductId} was not found.", 404);
            if (!product.IsActive)
                throw new DomainException($"Product '{product.Sku}' is inactive and cannot be ordered.");
        }

        var sequence = await _db.Orders.CountAsync() + 1;
        var order = new Order
        {
            OrderNumber = $"ORD-{DateTime.UtcNow.Year}-{sequence:D4}",
            CustomerName = request.CustomerName.Trim(),
            Status = OrderStatus.Pending,
            CreatedBy = createdBy
        };
        foreach (var line in lines)
        {
            order.Items.Add(new OrderItem
            {
                ProductId = line.ProductId,
                Quantity = line.Quantity,
                UnitPrice = products[line.ProductId].UnitPrice // price snapshot at order time
            });
        }
        order.History.Add(new OrderStatusHistory
        {
            FromStatus = null, ToStatus = OrderStatus.Pending, ChangedBy = createdBy, Note = "Order created"
        });

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        return await GetAsync(order.Id);
    }

    public async Task<OrderDto> ChangeStatusAsync(int id, ChangeOrderStatusRequest request, string changedBy)
    {
        var order = await WithDetails().FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new DomainException($"Order {id} was not found.", 404);

        var from = order.Status;
        var to = request.ToStatus;
        if (!OrderWorkflow.CanTransition(from, to))
            throw new DomainException(
                $"Transition {from} -> {to} is not allowed. Allowed: " +
                (OrderWorkflow.NextStatuses(from).Count == 0
                    ? "none (final status)"
                    : string.Join(", ", OrderWorkflow.NextStatuses(from))));

        if (to == OrderStatus.Approved)
            await DeductStockAsync(order, changedBy);
        else if (to == OrderStatus.Cancelled && from is OrderStatus.Approved or OrderStatus.Picking)
            await RestockAsync(order, changedBy);

        order.Status = to;
        order.UpdatedAtUtc = DateTime.UtcNow;
        order.History.Add(new OrderStatusHistory
        {
            FromStatus = from, ToStatus = to, ChangedBy = changedBy, Note = request.Note
        });
        await _db.SaveChangesAsync();
        return await GetAsync(order.Id);
    }

    private async Task DeductStockAsync(Order order, string changedBy)
    {
        // Validate every line first so approval is all-or-nothing.
        foreach (var item in order.Items)
        {
            var product = item.Product!;
            if (product.StockQuantity < item.Quantity)
                throw new DomainException(
                    $"Insufficient stock for '{product.Sku}': have {product.StockQuantity}, need {item.Quantity}.");
        }
        foreach (var item in order.Items)
        {
            var product = item.Product!;
            product.StockQuantity -= item.Quantity;
            product.UpdatedAtUtc = DateTime.UtcNow;
            _db.StockMovements.Add(new StockMovement
            {
                ProductId = product.Id, Type = MovementType.Outbound, QuantityDelta = -item.Quantity,
                ResultingStock = product.StockQuantity,
                Reason = $"Order {order.OrderNumber} approved", CreatedBy = changedBy
            });
        }
        await Task.CompletedTask;
    }

    private async Task RestockAsync(Order order, string changedBy)
    {
        foreach (var item in order.Items)
        {
            var product = item.Product!;
            product.StockQuantity += item.Quantity;
            product.UpdatedAtUtc = DateTime.UtcNow;
            _db.StockMovements.Add(new StockMovement
            {
                ProductId = product.Id, Type = MovementType.Inbound, QuantityDelta = item.Quantity,
                ResultingStock = product.StockQuantity,
                Reason = $"Order {order.OrderNumber} cancelled, stock returned", CreatedBy = changedBy
            });
        }
        await Task.CompletedTask;
    }

    public async Task<DashboardStatsDto> DashboardStatsAsync()
    {
        var products = await _db.Products.AsNoTracking().Where(p => p.IsActive).ToListAsync();
        var orders = await WithDetails().AsNoTracking().ToListAsync();
        var open = orders.Where(o => o.Status is not (OrderStatus.Delivered or OrderStatus.Cancelled)).ToList();
        return new DashboardStatsDto(
            TotalProducts: products.Count,
            LowStockProducts: products.Count(p => p.IsLowStock),
            TotalOrders: orders.Count,
            PendingOrders: orders.Count(o => o.Status == OrderStatus.Pending),
            OrdersInProgress: orders.Count(o => o.Status is OrderStatus.Approved or OrderStatus.Picking or OrderStatus.Shipped),
            InventoryValue: products.Sum(p => p.StockQuantity * p.UnitPrice),
            OpenOrdersValue: open.Sum(o => o.TotalAmount));
    }
}
