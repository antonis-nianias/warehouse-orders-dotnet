using Microsoft.EntityFrameworkCore;
using WarehouseOrders.Api.Auth;
using WarehouseOrders.Api.Data;
using WarehouseOrders.Api.Domain;
using WarehouseOrders.Api.Dtos;
using WarehouseOrders.Api.Services;
using Xunit;

namespace WarehouseOrders.Tests;

public class ServiceTests
{
    private static AppDbContext NewDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Product> SeedProduct(AppDbContext db, string sku = "T-1", int stock = 50, int reorder = 10)
    {
        var p = new Product { Sku = sku, Name = "Test product", Category = "Test", UnitPrice = 10m, StockQuantity = stock, ReorderLevel = reorder };
        db.Products.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public void Workflow_AllowsOnlyDefinedTransitions()
    {
        Assert.True(OrderWorkflow.CanTransition(OrderStatus.Pending, OrderStatus.Approved));
        Assert.True(OrderWorkflow.CanTransition(OrderStatus.Picking, OrderStatus.Shipped));
        Assert.False(OrderWorkflow.CanTransition(OrderStatus.Pending, OrderStatus.Shipped));
        Assert.False(OrderWorkflow.CanTransition(OrderStatus.Delivered, OrderStatus.Cancelled));
        Assert.False(OrderWorkflow.CanTransition(OrderStatus.Cancelled, OrderStatus.Pending));
    }

    [Fact]
    public async Task ApproveOrder_DeductsStock_AndWritesMovementAndHistory()
    {
        await using var db = NewDb();
        var product = await SeedProduct(db, stock: 50);
        var orders = new OrderService(db);

        var created = await orders.CreateAsync(
            new CreateOrderRequest("Customer A", new() { new(product.Id, 12) }), "op@test.local");
        Assert.Equal("Pending", created.Status);
        Assert.Equal(120m, created.TotalAmount);
        Assert.Equal(50, (await db.Products.FindAsync(product.Id))!.StockQuantity); // no deduction yet

        var approved = await orders.ChangeStatusAsync(
            created.Id, new ChangeOrderStatusRequest(OrderStatus.Approved, "ok"), "mgr@test.local");
        Assert.Equal("Approved", approved.Status);
        Assert.Equal(38, (await db.Products.FindAsync(product.Id))!.StockQuantity);
        Assert.Contains(await db.StockMovements.ToListAsync(),
            m => m.Type == MovementType.Outbound && m.QuantityDelta == -12 && m.ResultingStock == 38);
        Assert.Equal(2, approved.History.Count); // created + approved (audit trail)
    }

    [Fact]
    public async Task ApproveOrder_WithInsufficientStock_FailsAndKeepsStock()
    {
        await using var db = NewDb();
        var product = await SeedProduct(db, stock: 5);
        var orders = new OrderService(db);
        var created = await orders.CreateAsync(
            new CreateOrderRequest("Customer B", new() { new(product.Id, 9) }), "op@test.local");

        var ex = await Assert.ThrowsAsync<DomainException>(() => orders.ChangeStatusAsync(
            created.Id, new ChangeOrderStatusRequest(OrderStatus.Approved, null), "mgr@test.local"));
        Assert.Contains("Insufficient stock", ex.Message);
        Assert.Equal(5, (await db.Products.FindAsync(product.Id))!.StockQuantity);
    }

    [Fact]
    public async Task CancelApprovedOrder_Restocks()
    {
        await using var db = NewDb();
        var product = await SeedProduct(db, stock: 30);
        var orders = new OrderService(db);
        var created = await orders.CreateAsync(
            new CreateOrderRequest("Customer C", new() { new(product.Id, 10) }), "op@test.local");
        await orders.ChangeStatusAsync(created.Id, new(OrderStatus.Approved, null), "mgr@test.local");
        Assert.Equal(20, (await db.Products.FindAsync(product.Id))!.StockQuantity);

        var cancelled = await orders.ChangeStatusAsync(
            created.Id, new(OrderStatus.Cancelled, "customer withdrew"), "mgr@test.local");
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Equal(30, (await db.Products.FindAsync(product.Id))!.StockQuantity);
    }

    [Fact]
    public async Task InvalidTransition_IsRejected()
    {
        await using var db = NewDb();
        var product = await SeedProduct(db);
        var orders = new OrderService(db);
        var created = await orders.CreateAsync(
            new CreateOrderRequest("Customer D", new() { new(product.Id, 1) }), "op@test.local");

        await Assert.ThrowsAsync<DomainException>(() => orders.ChangeStatusAsync(
            created.Id, new(OrderStatus.Delivered, null), "op@test.local"));
    }

    [Fact]
    public async Task LowStock_AndPagination_AndSearch_Work()
    {
        await using var db = NewDb();
        await SeedProduct(db, "A-1", stock: 3, reorder: 10);
        await SeedProduct(db, "A-2", stock: 100, reorder: 10);
        await SeedProduct(db, "B-1", stock: 10, reorder: 10);
        var products = new ProductService(db);

        var low = await products.LowStockAsync();
        Assert.Equal(2, low.Count);

        var page = await products.ListAsync(search: "a-", category: null, lowStockOnly: false, page: 1, pageSize: 1);
        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(2, page.TotalPages);
    }

    [Fact]
    public async Task StockMovement_BelowZero_IsRejected()
    {
        await using var db = NewDb();
        var product = await SeedProduct(db, stock: 4);
        var products = new ProductService(db);

        await Assert.ThrowsAsync<DomainException>(() => products.ApplyStockMovementAsync(
            product.Id, new StockMovementRequest(MovementType.Outbound, -5, "test"), "op@test.local"));

        var updated = await products.ApplyStockMovementAsync(
            product.Id, new StockMovementRequest(MovementType.Inbound, 6, "delivery"), "op@test.local");
        Assert.Equal(10, updated.StockQuantity);
    }

    [Fact]
    public async Task DuplicateSku_IsRejected()
    {
        await using var db = NewDb();
        var products = new ProductService(db);
        var request = new CreateProductRequest("X-1", "Item", "Cat", null, 5m, 10, 2);
        await products.CreateAsync(request, "admin@test.local");
        var ex = await Assert.ThrowsAsync<DomainException>(() => products.CreateAsync(request, "admin@test.local"));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task Login_WithSeededDemoUser_ReturnsJwtWithRole_AndWrongPasswordFails()
    {
        await using var db = NewDb();
        await DbSeeder.SeedAsync(db);
        var jwt = new JwtTokenService(new JwtOptions { SigningKey = "test-signing-key-at-least-32-chars-long!!" });
        var auth = new AuthService(db, jwt);

        var ok = await auth.LoginAsync(new LoginRequest("admin@warehouse.local", DbSeeder.DemoPassword));
        Assert.Equal("Admin", ok.Role);
        Assert.Equal(3, ok.Token.Split('.').Length); // header.payload.signature

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => auth.LoginAsync(new LoginRequest("admin@warehouse.local", "wrong-password")));
        Assert.Equal(401, ex.StatusCode);
    }

    [Fact]
    public void Validators_RejectInvalidInput()
    {
        var productValidator = new CreateProductRequestValidator();
        Assert.False(productValidator.Validate(
            new CreateProductRequest("", "", "", null, -1m, -5, -1)).IsValid);

        var orderValidator = new CreateOrderRequestValidator();
        Assert.False(orderValidator.Validate(
            new CreateOrderRequest("", new List<CreateOrderItemRequest>())).IsValid);
        Assert.True(orderValidator.Validate(
            new CreateOrderRequest("Customer", new() { new(1, 2) })).IsValid);
    }
}
