using Microsoft.EntityFrameworkCore;
using WarehouseOrders.Api.Auth;
using WarehouseOrders.Api.Data;
using WarehouseOrders.Api.Domain;
using WarehouseOrders.Api.Dtos;

namespace WarehouseOrders.Api.Services;

public class AuthService
{
    private readonly AppDbContext _db;
    private readonly JwtTokenService _jwt;

    public AuthService(AppDbContext db, JwtTokenService jwt)
    {
        _db = db;
        _jwt = jwt;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email.Trim().ToLowerInvariant());
        // Same error for unknown user and wrong password: do not leak which accounts exist.
        if (user is null || !user.IsActive || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new DomainException("Invalid email or password.", 401);

        var (token, expires) = _jwt.CreateToken(user);
        return new AuthResponse(token, user.Email, user.FullName, user.Role.ToString(), expires);
    }

    public async Task<UserDto> RegisterAsync(RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(request.FullName) || request.Password.Length < 8)
            throw new DomainException("Full name is required and password must be at least 8 characters.");
        if (await _db.Users.AnyAsync(u => u.Email == email))
            throw new DomainException($"A user with email '{email}' already exists.", 409);

        var user = new User
        {
            Email = email,
            FullName = request.FullName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            Role = request.Role
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return new UserDto(user.Id, user.Email, user.FullName, user.Role.ToString(), user.IsActive);
    }
}
