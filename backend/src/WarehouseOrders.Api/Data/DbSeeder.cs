using Microsoft.EntityFrameworkCore;
using WarehouseOrders.Api.Domain;

namespace WarehouseOrders.Api.Data;

/// <summary>
/// Seeds demo users and sample warehouse data on first run (empty database).
/// Demo password for every seeded account: Demo123! — change before any real deployment.
/// </summary>
public static class DbSeeder
{
    public const string DemoPassword = "Demo123!";

    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();

        if (!await db.Users.AnyAsync())
        {
            var hash = BCrypt.Net.BCrypt.HashPassword(DemoPassword);
            db.Users.AddRange(
                new User { Email = "admin@warehouse.local", FullName = "Demo Admin", PasswordHash = hash, Role = UserRole.Admin },
                new User { Email = "manager@warehouse.local", FullName = "Demo Manager", PasswordHash = hash, Role = UserRole.Manager },
                new User { Email = "operator@warehouse.local", FullName = "Demo Operator", PasswordHash = hash, Role = UserRole.Operator },
                new User { Email = "viewer@warehouse.local", FullName = "Demo Viewer", PasswordHash = hash, Role = UserRole.Viewer });
            await db.SaveChangesAsync();
        }

        if (!await db.Products.AnyAsync())
        {
            var products = new List<Product>
            {
                new() { Sku = "DR-1001", Name = "Interior door panel, oak finish", Category = "Doors", UnitPrice = 84.50m, StockQuantity = 120, ReorderLevel = 25 },
                new() { Sku = "DR-1002", Name = "Security door frame, steel", Category = "Doors", UnitPrice = 132.00m, StockQuantity = 8, ReorderLevel = 15 },
                new() { Sku = "HW-2001", Name = "Stainless hinge set (pair)", Category = "Hardware", UnitPrice = 6.90m, StockQuantity = 640, ReorderLevel = 100 },
                new() { Sku = "HW-2002", Name = "Cylinder lock, 70mm", Category = "Hardware", UnitPrice = 14.25m, StockQuantity = 45, ReorderLevel = 50 },
                new() { Sku = "WD-3001", Name = "MDF board 18mm, 2440x1220", Category = "Boards", Unit = "sheet", UnitPrice = 38.75m, StockQuantity = 210, ReorderLevel = 40 },
                new() { Sku = "WD-3002", Name = "Laminate sheet, walnut", Category = "Boards", Unit = "sheet", UnitPrice = 22.40m, StockQuantity = 5, ReorderLevel = 30 },
                new() { Sku = "PK-4001", Name = "Packaging carton, large", Category = "Packaging", UnitPrice = 1.85m, StockQuantity = 1500, ReorderLevel = 300 },
                new() { Sku = "PK-4002", Name = "Stretch film roll, 50cm", Category = "Packaging", Unit = "roll", UnitPrice = 7.60m, StockQuantity = 90, ReorderLevel = 40 },
            };
            db.Products.AddRange(products);
            await db.SaveChangesAsync();

            foreach (var p in products)
            {
                db.StockMovements.Add(new StockMovement
                {
                    ProductId = p.Id, Type = MovementType.Inbound, QuantityDelta = p.StockQuantity,
                    ResultingStock = p.StockQuantity, Reason = "Initial stock (seed)", CreatedBy = "system"
                });
            }

            var order = new Order
            {
                OrderNumber = "ORD-2026-0001", CustomerName = "Demo Customer IKE",
                Status = OrderStatus.Pending, CreatedBy = "operator@warehouse.local"
            };
            order.Items.Add(new OrderItem { ProductId = products[0].Id, Quantity = 10, UnitPrice = products[0].UnitPrice });
            order.Items.Add(new OrderItem { ProductId = products[2].Id, Quantity = 20, UnitPrice = products[2].UnitPrice });
            order.History.Add(new OrderStatusHistory
            {
                FromStatus = null, ToStatus = OrderStatus.Pending,
                ChangedBy = "operator@warehouse.local", Note = "Order created (seed)"
            });
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }
    }
}
