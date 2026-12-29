using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseOrders.Api.Auth;
using WarehouseOrders.Api.Domain;
using WarehouseOrders.Api.Dtos;
using WarehouseOrders.Api.Services;

namespace WarehouseOrders.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public abstract class ApiControllerBase : ControllerBase
{
    protected string CurrentUserEmail =>
        User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "unknown";

    protected async Task<IActionResult?> ValidateAsync<T>(IValidator<T> validator, T model)
    {
        var result = await validator.ValidateAsync(model);
        return result.IsValid
            ? null
            : BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.ErrorMessage)) });
    }
}

[ApiController]
[Route("api/auth")]
public class AuthController : ApiControllerBase
{
    private readonly AuthService _auth;
    public AuthController(AuthService auth) => _auth = auth;

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(
        LoginRequest request, [FromServices] IValidator<LoginRequest> validator)
    {
        if (await ValidateAsync(validator, request) is { } error) return error;
        return Ok(await _auth.LoginAsync(request));
    }

    [HttpGet("me")]
    [Authorize]
    public ActionResult<UserDto> Me() => Ok(new UserDto(
        int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0"),
        CurrentUserEmail,
        User.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
        User.FindFirstValue(ClaimTypes.Role) ?? string.Empty,
        true));

    /// <summary>Only an Admin can create accounts (no public self-registration).</summary>
    [HttpPost("register")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<ActionResult<UserDto>> Register(RegisterRequest request) =>
        Ok(await _auth.RegisterAsync(request));
}

[ApiController]
[Route("api/products")]
[Authorize]
public class ProductsController : ApiControllerBase
{
    private readonly ProductService _products;
    public ProductsController(ProductService products) => _products = products;

    [HttpGet]
    public async Task<ActionResult<PagedResult<ProductDto>>> List(
        [FromQuery] string? search, [FromQuery] string? category,
        [FromQuery] bool lowStockOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Ok(await _products.ListAsync(search, category, lowStockOnly, page, pageSize));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProductDto>> Get(int id) => Ok(await _products.GetAsync(id));

    [HttpPost]
    [Authorize(Policy = Policies.ManagerOrAdmin)]
    public async Task<IActionResult> Create(
        CreateProductRequest request, [FromServices] IValidator<CreateProductRequest> validator)
    {
        if (await ValidateAsync(validator, request) is { } error) return error;
        var created = await _products.CreateAsync(request, CurrentUserEmail);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.ManagerOrAdmin)]
    public async Task<ActionResult<ProductDto>> Update(int id, UpdateProductRequest request) =>
        Ok(await _products.UpdateAsync(id, request));

    [HttpPost("{id:int}/stock-movements")]
    [Authorize(Policy = Policies.OperatorOrAbove)]
    public async Task<IActionResult> AddStockMovement(
        int id, StockMovementRequest request, [FromServices] IValidator<StockMovementRequest> validator)
    {
        if (await ValidateAsync(validator, request) is { } error) return error;
        return Ok(await _products.ApplyStockMovementAsync(id, request, CurrentUserEmail));
    }
}

[ApiController]
[Route("api/inventory")]
[Authorize]
public class InventoryController : ApiControllerBase
{
    private readonly ProductService _products;
    public InventoryController(ProductService products) => _products = products;

    /// <summary>Low-stock alerts: active products at or below their reorder level.</summary>
    [HttpGet("low-stock")]
    public async Task<ActionResult<IReadOnlyList<ProductDto>>> LowStock() =>
        Ok(await _products.LowStockAsync());

    [HttpGet("movements")]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> Movements(
        [FromQuery] int? productId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Ok(await _products.ListMovementsAsync(productId, page, pageSize));
}

[ApiController]
[Route("api/orders")]
[Authorize]
public class OrdersController : ApiControllerBase
{
    private readonly OrderService _orders;
    public OrdersController(OrderService orders) => _orders = orders;

    [HttpGet]
    public async Task<ActionResult<PagedResult<OrderDto>>> List(
        [FromQuery] OrderStatus? status, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Ok(await _orders.ListAsync(status, search, page, pageSize));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderDto>> Get(int id) => Ok(await _orders.GetAsync(id));

    [HttpPost]
    [Authorize(Policy = Policies.OperatorOrAbove)]
    public async Task<IActionResult> Create(
        CreateOrderRequest request, [FromServices] IValidator<CreateOrderRequest> validator)
    {
        if (await ValidateAsync(validator, request) is { } error) return error;
        var created = await _orders.CreateAsync(request, CurrentUserEmail);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Approve / pick / ship / deliver / cancel, per the workflow rules.</summary>
    [HttpPatch("{id:int}/status")]
    [Authorize(Policy = Policies.OperatorOrAbove)]
    public async Task<ActionResult<OrderDto>> ChangeStatus(int id, ChangeOrderStatusRequest request) =>
        Ok(await _orders.ChangeStatusAsync(id, request, CurrentUserEmail));
}

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController : ApiControllerBase
{
    private readonly OrderService _orders;
    public DashboardController(OrderService orders) => _orders = orders;

    [HttpGet("stats")]
    public async Task<ActionResult<DashboardStatsDto>> Stats() =>
        Ok(await _orders.DashboardStatsAsync());
}
