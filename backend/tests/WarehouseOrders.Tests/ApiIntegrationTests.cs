using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using WarehouseOrders.Api.Dtos;
using Xunit;

namespace WarehouseOrders.Tests;

/// <summary>End-to-end HTTP tests against the real API (in-memory DB, seeded demo data).</summary>
public class ApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiIntegrationTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    private async Task<string> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(email, "Demo123!"));
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        return auth!.Token;
    }

    [Fact]
    public async Task Health_IsPublic_AndProducts_RequireAuth()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/products")).StatusCode);
    }

    [Fact]
    public async Task Login_ThenListProducts_AndLowStock()
    {
        var token = await LoginAsync("operator@warehouse.local");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var products = await _client.GetFromJsonAsync<PagedResult<ProductDto>>("/api/products?pageSize=50");
        Assert.NotNull(products);
        Assert.True(products!.TotalCount >= 8); // seeded catalogue

        var lowStock = await _client.GetFromJsonAsync<List<ProductDto>>("/api/inventory/low-stock");
        Assert.NotNull(lowStock);
        Assert.All(lowStock!, p => Assert.True(p.IsLowStock));
    }

    [Fact]
    public async Task Viewer_CannotCreateOrder_ButOperatorCan()
    {
        var viewerToken = await LoginAsync("viewer@warehouse.local");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var forbidden = await _client.PostAsJsonAsync("/api/orders",
            new CreateOrderRequest("Viewer attempt", new() { new(1, 1) }));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var operatorToken = await LoginAsync("operator@warehouse.local");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", operatorToken);
        var created = await _client.PostAsJsonAsync("/api/orders",
            new CreateOrderRequest("Integration Customer", new() { new(1, 2) }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>();
        Assert.Equal("Pending", order!.Status);
        Assert.Contains("Approved", order.NextStatuses);
    }
}
