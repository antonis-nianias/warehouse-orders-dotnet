using Microsoft.EntityFrameworkCore;
using WarehouseOrders.Api.Data;
using WarehouseOrders.Api.Domain;
using WarehouseOrders.Api.Dtos;

namespace WarehouseOrders.Api.Services;

public class ProductService
{
    private readonly AppDbContext _db;
    public ProductService(AppDbContext db) => _db = db;

    public static ProductDto ToDto(Product p) => new(
        p.Id, p.Sku, p.Name, p.Category, p.Unit, p.UnitPrice,
        p.StockQuantity, p.ReorderLevel, p.IsLowStock, p.IsActive);

    public async Task<PagedResult<ProductDto>> ListAsync(
        string? search, string? category, bool lowStockOnly, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Products.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(p => p.Category == category);
        if (lowStockOnly)
            query = query.Where(p => p.StockQuantity <= p.ReorderLevel);

        var total = await query.CountAsync();
        var items = await query.OrderBy(p => p.Sku)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<ProductDto>(items.Select(ToDto).ToList(), page, pageSize, total);
    }

    public async Task<ProductDto> GetAsync(int id)
    {
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new DomainException($"Product {id} was not found.", 404);
        return ToDto(product);
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, string createdBy)
    {
        var sku = request.Sku.Trim().ToUpperInvariant();
        if (await _db.Products.AnyAsync(p => p.Sku == sku))
            throw new DomainException($"A product with SKU '{sku}' already exists.", 409);

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Category = request.Category.Trim(),
            Unit = string.IsNullOrWhiteSpace(request.Unit) ? "pcs" : request.Unit.Trim(),
            UnitPrice = request.UnitPrice,
            StockQuantity = request.InitialStock,
            ReorderLevel = request.ReorderLevel
        };
        _db.Products.Add(product);
        await _db.SaveChangesAsync();

        if (request.InitialStock != 0)
        {
            _db.StockMovements.Add(new StockMovement
            {
                ProductId = product.Id, Type = MovementType.Inbound,
                QuantityDelta = request.InitialStock, ResultingStock = product.StockQuantity,
                Reason = "Initial stock", CreatedBy = createdBy
            });
            await _db.SaveChangesAsync();
        }
        return ToDto(product);
    }

    public async Task<ProductDto> UpdateAsync(int id, UpdateProductRequest request)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new DomainException($"Product {id} was not found.", 404);
        product.Name = request.Name.Trim();
        product.Category = request.Category.Trim();
        product.Unit = string.IsNullOrWhiteSpace(request.Unit) ? product.Unit : request.Unit.Trim();
        product.UnitPrice = request.UnitPrice;
        product.ReorderLevel = request.ReorderLevel;
        product.IsActive = request.IsActive;
        product.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return ToDto(product);
    }

    /// <summary>Applies a signed stock change and records it in the movement ledger.</summary>
    public async Task<ProductDto> ApplyStockMovementAsync(
        int productId, StockMovementRequest request, string createdBy)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new DomainException($"Product {productId} was not found.", 404);

        var newStock = product.StockQuantity + request.QuantityDelta;
        if (newStock < 0)
            throw new DomainException(
                $"Insufficient stock for '{product.Sku}': have {product.StockQuantity}, requested change {request.QuantityDelta}.");

        product.StockQuantity = newStock;
        product.UpdatedAtUtc = DateTime.UtcNow;
        _db.StockMovements.Add(new StockMovement
        {
            ProductId = product.Id, Type = request.Type, QuantityDelta = request.QuantityDelta,
            ResultingStock = newStock, Reason = request.Reason.Trim(), CreatedBy = createdBy
        });
        await _db.SaveChangesAsync();
        return ToDto(product);
    }

    public async Task<PagedResult<StockMovementDto>> ListMovementsAsync(int? productId, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _db.StockMovements.AsNoTracking().Include(m => m.Product).AsQueryable();
        if (productId.HasValue)
            query = query.Where(m => m.ProductId == productId.Value);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var dtos = items.Select(m => new StockMovementDto(
            m.Id, m.ProductId, m.Product?.Sku ?? string.Empty, m.Type.ToString(),
            m.QuantityDelta, m.ResultingStock, m.Reason, m.CreatedBy, m.CreatedAtUtc)).ToList();
        return new PagedResult<StockMovementDto>(dtos, page, pageSize, total);
    }

    public async Task<IReadOnlyList<ProductDto>> LowStockAsync()
    {
        var items = await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.StockQuantity <= p.ReorderLevel)
            .OrderBy(p => p.StockQuantity).ToListAsync();
        return items.Select(ToDto).ToList();
    }
}
