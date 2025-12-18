using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore; // <-- thêm dòng này
using VitoEShop.API.Data;
using VitoEShop.API.Options;
using VitoEShop.API.Services;
using static VitoEShop.API.Models.Entities;

namespace VitoEShop.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly JwtOptions _jwt;
    private readonly IEmailSender _emailSender;

    public AuthController(AppDbContext db, IOptions<JwtOptions> jwt, IEmailSender emailSender)
    {
        _db = db;
        _jwt = jwt.Value;
        _emailSender = emailSender;
    }

    public record LoginRequest(string Email, string Password);
    public record RegisterRequest(string Email, string Password, string FullName);
    public record ForgotPasswordRequest(string Email);
    public record ResetPasswordRequest(string Token, string NewPassword);

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest dto)
    {
        var email = (dto.Email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(dto.Password))
            return BadRequest(new { message = "Email and password are required" });

        var normalizedEmail = email.ToLower();

        var exists = await _db.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail);
        if (exists)
            return Conflict(new { message = "Email already registered" });

        // 1. Tạo User mới
        var user = new User
        {
            Email = email,
            FullName = dto.FullName?.Trim() ?? email,
            PasswordHash = HashPassword(dto.Password)
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        // 2. Customer: tìm theo email, nếu có thì link UserId, nếu không thì tạo mới
        var existingCustomer = await _db.Customers
            .FirstOrDefaultAsync(c => c.Email.ToLower() == normalizedEmail);

        if (existingCustomer is null)
        {
            var customer = new Customer
            {
                UserId = user.UserId,
                Email = email,
                FullName = user.FullName,
                CreatedAtUtc = DateTime.UtcNow
            };
            _db.Customers.Add(customer);
        }
        else
        {
            // Nếu đã có Customer nhưng chưa gắn UserId thì gắn luôn
            if (existingCustomer.UserId is null)
            {
                existingCustomer.UserId = user.UserId;
                existingCustomer.UpdatedAtUtc = DateTime.UtcNow;
            }
        }

        await _db.SaveChangesAsync();

        // 3. Tạo token & set cookie như cũ
        var token = CreateToken(user);
        SetAuthCookie(token);
        return Ok(new { ok = true });
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest dto)
    {
        var email = (dto.Email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(email)) return Ok(new { ok = true });

        var normalizedEmail = email.ToLower();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail);
        if (user is not null)
        {
            var token = await CreatePasswordResetToken(user.UserId);
            var resetLink = $"https://localhost:3000/auth/reset-password/{token}";
            await _emailSender.SendPasswordResetAsync(user.Email, resetLink);
        }

        return Ok(new { ok = true });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest dto)
    {
        var tokenValue = (dto.Token ?? string.Empty).Trim();
        var newPassword = dto.NewPassword ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tokenValue) || string.IsNullOrWhiteSpace(newPassword))
            return BadRequest(new { message = "Invalid or expired token" });

        var resetToken = await _db.PasswordResetTokens
            .FirstOrDefaultAsync(t => t.Token == tokenValue);

        var now = DateTime.UtcNow;
        if (resetToken is null || resetToken.UsedAtUtc is not null || resetToken.ExpiresAtUtc < now)
            return BadRequest(new { message = "Invalid or expired token" });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserId == resetToken.UserId);
        if (user is null)
            return BadRequest(new { message = "Invalid or expired token" });

        user.PasswordHash = HashPassword(newPassword);
        user.UpdatedAtUtc = now;
        resetToken.UsedAtUtc = now;

        await _db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    [HttpPost("login")]
    public IActionResult Login([FromBody] LoginRequest dto)
    {
        var email = (dto.Email ?? string.Empty).Trim();
        var user = _db.Users.FirstOrDefault(u => u.Email.ToLower() == email.ToLower());
        if (user is null) return Unauthorized(new { message = "Invalid credentials" });

        var incoming = HashPassword(dto.Password ?? string.Empty);
        if (!incoming.SequenceEqual(user.PasswordHash ?? Array.Empty<byte>()))
            return Unauthorized(new { message = "Invalid credentials" });

        var token = CreateToken(user);
        SetAuthCookie(token);
        return Ok(new { ok = true });
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete("vito_access_token", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None
        });
        return Ok(new { ok = true });
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me()
    {
        var userId = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var email = User.FindFirstValue(JwtRegisteredClaimNames.Email);
        var name = User.Identity?.Name;
        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray();
        return Ok(new { userId, email, name, roles });
    }

    private string CreateToken(User user)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Name, user.FullName)
        };

        // add roles if any
        var userRoles = from ur in _db.UserRoles
                        join r in _db.Roles on ur.RoleId equals r.RoleId
                        where ur.UserId == user.UserId
                        select r.Name;

        foreach (var role in userRoles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        // Fallback: nếu user.IsAdmin = true mà chưa có role "Admin" thì add luôn
        if (user.IsAdmin && !claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "Admin"))
        {
            claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwt.ExpiryMinutes),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    private async Task<string> CreatePasswordResetToken(Guid userId)
    {
        string token;
        do
        {
            token = GenerateResetToken();
        }
        while (await _db.PasswordResetTokens.AnyAsync(t => t.Token == token));

        var now = DateTime.UtcNow;
        var entry = new PasswordResetToken
        {
            UserId = userId,
            Token = token,
            ExpiresAtUtc = now.AddMinutes(30),
            CreatedAtUtc = now
        };
        _db.PasswordResetTokens.Add(entry);
        await _db.SaveChangesAsync();
        return token;
    }

    private static string GenerateResetToken()
    {
        Span<byte> buffer = stackalloc byte[32];
        RandomNumberGenerator.Fill(buffer);
        return Convert.ToBase64String(buffer)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    private static byte[] HashPassword(string password)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(password));
    }

    private void SetAuthCookie(string token)
    {
        Response.Cookies.Append("vito_access_token", token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None,
            Expires = DateTimeOffset.UtcNow.AddMinutes(_jwt.ExpiryMinutes)
        });
    }
}
