using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Pine.WebApi;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(PineDb db, IPasswordHasher<User> hasher, TokenService tokens) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest input, CancellationToken ct)
    {
        var email = input.Email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Trim().Length < 2) return BadRequest();
        if (await db.Users.AnyAsync(x => x.Email == email, ct)) return Conflict();
        var user = new User { Email = email, DisplayName = input.DisplayName.Trim() };
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        db.Users.Add(user); db.Record("user.registered", user.Id, user.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Conflict(); }
        return Created("/api/profile", tokens.Issue(user));
    }
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest input, CancellationToken ct)
    {
        var email = input.Email.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email, ct);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Unauthorized();
        return Ok(tokens.Issue(user));
    }
}
[ApiController, Authorize, Route("api/profile")]
public sealed class ProfileController(PineDb db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var user = await db.Users.FindAsync([Actor], ct);
        return user is null ? NotFound() : Ok(new { user.Id, user.DisplayName, user.Email, user.Role, user.CreatedAt });
    }
    [HttpPut]
    public async Task<IActionResult> Update(ProfileRequest input, CancellationToken ct)
    {
        if (input.DisplayName.Trim().Length < 2) return BadRequest();
        var user = await db.Users.FindAsync([Actor], ct);
        if (user is null) return NotFound();
        user.DisplayName = input.DisplayName.Trim(); db.Record("profile.updated", user.Id, Actor);
        await db.SaveChangesAsync(ct); return NoContent();
    }
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
