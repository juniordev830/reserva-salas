using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ReservaSalas;
using ReservaSalas.Api;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default required");
var authority = builder.Configuration["Jwt:Authority"];
var secret = builder.Configuration["Jwt:Key"] ?? "";
if (string.IsNullOrWhiteSpace(authority) && Encoding.UTF8.GetByteCount(secret) < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 bytes");
builder.Services.AddDbContext<BookingDb>(o => o.UseNpgsql(connection));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => {
    // Preserve the original JWT claim names so nameid cannot impersonate sub.
    o.MapInboundClaims = false;
    if (!string.IsNullOrWhiteSpace(authority)) {
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw new InvalidOperationException("OIDC authority must use HTTPS");
        o.Authority = authority;
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "reserva-salas";
        o.TokenValidationParameters.ClockSkew = TimeSpan.FromMinutes(1);
        o.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience = false;
        return;
    }
    o.TokenValidationParameters = new TokenValidationParameters {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "reserva-salas",
        // JWT audiences are case-sensitive identifiers, not normalized URLs.
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"] ?? "reserva-salas",
        IgnoreTrailingSlashWhenValidatingAudience = false,
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }, ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1)
    };
});
// The role alone does not identify an accountable actor. Apply the same
// unambiguous subject requirement to ordinary and administrative routes.
builder.Services.AddAuthorization(o => {
    o.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
        .RequireAssertion(context => Actor(context.User) is not null).Build();
    o.AddPolicy("Admin", p => p.RequireAuthenticatedUser()
        .RequireAssertion(context => Actor(context.User) is not null && IsAdmin(context.User)));
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p.WithOrigins(builder.Configuration["Frontend:Origin"] ?? "http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
var app = builder.Build();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
if (builder.Configuration.GetValue<bool>("ApplyMigrations")) {
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<BookingDb>().Database.MigrateAsync();
}
app.UseCors("frontend"); app.UseAuthentication(); app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
var api = app.MapGroup("/api").RequireAuthorization();
api.MapGet("/rooms", async (BookingDb db, CancellationToken ct) =>
    Results.Ok(await db.Rooms.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct)));
api.MapPost("/rooms", async (RoomInput input, BookingDb db, CancellationToken ct) => {
    if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 120 || !TextoAgenda.RotuloLegivel(input.Name) || input.Capacity is < 1 or > 10000) return Results.BadRequest(new { error = "Invalid room" });
    var room = new Room { Name = input.Name.Trim(), Capacity = input.Capacity, Active = true };
    if (await db.Rooms.AnyAsync(r => r.Name == room.Name, ct)) return Results.Conflict(new { error = "Room name already exists" });
    db.Rooms.Add(room);
    try { await db.SaveChangesAsync(ct); }
    catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Results.Conflict(new { error = "Room name already exists" }); }
    return Results.Created($"/api/rooms/{room.Id}", room);
}).RequireAuthorization("Admin");
api.MapGet("/bookings", async (int? roomId, BookingDb db, ClaimsPrincipal user, CancellationToken ct) => {
    var actor = Actor(user);
    if (actor is null) return Results.Forbid();
    var query = db.Bookings.AsNoTracking();
    if (!IsAdmin(user)) query = query.Where(b => b.OwnerId == actor);
    if (roomId.HasValue) query = query.Where(b => b.RoomId == roomId.Value);
    return Results.Ok(await query.OrderBy(b => b.StartsAt).Take(500).ToListAsync(ct));
});
api.MapPost("/bookings", async (BookingInput input, BookingDb db, ClaimsPrincipal user, CancellationToken ct) => {
    if (input.RoomId <= 0 || input.StartsAt.Offset != TimeSpan.Zero || input.EndsAt.Offset != TimeSpan.Zero || input.EndsAt <= input.StartsAt || input.StartsAt == default || input.EndsAt == default || input.StartsAt.Ticks % 10 != 0 || input.EndsAt.Ticks % 10 != 0)
        return Results.BadRequest(new { error = "Use UTC timestamps with microsecond precision and end after start" });
    var actor = Actor(user);
    if (actor is null) return Results.Forbid();
    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    try {
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == input.RoomId && r.Active, ct);
        if (room is null) return Results.NotFound(new { error = "Room not found" });
        var conflict = await db.Bookings.AnyAsync(b => b.RoomId == input.RoomId && b.StartsAt < input.EndsAt && b.EndsAt > input.StartsAt, ct);
        if (conflict) return Results.Conflict(new { error = "Room already booked" });
        var booking = new Booking { RoomId = input.RoomId, StartsAt = input.StartsAt, EndsAt = input.EndsAt, OwnerId = actor };
        db.Bookings.Add(booking); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return Results.Created($"/api/bookings/{booking.Id}", booking);
    } catch (Exception e) when (e.GetBaseException() is Npgsql.PostgresException { SqlState: "40001" or "23P01" or "40P01" }) {
        // EF may wrap a serialization failure in InvalidOperationException.
        return Results.Conflict(new { error = "Concurrent booking; retry" });
    }
});
api.MapDelete("/bookings/{id:int}", async (int id, BookingDb db, ClaimsPrincipal user, CancellationToken ct) => {
    var actor = Actor(user);
    if (actor is null) return Results.Forbid();
    // Query only accessible rows: another owner's ID is indistinguishable
    // from a missing ID, and no inaccessible booking is loaded or removed.
    var query = db.Bookings.AsQueryable();
    if (!IsAdmin(user)) query = query.Where(b => b.OwnerId == actor);
    var booking = await query.SingleOrDefaultAsync(b => b.Id == id, ct);
    if (booking is null) return Results.NotFound();
    db.Bookings.Remove(booking);
    try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Results.NotFound(); }
    return Results.NoContent();
});
app.Run();

static string? Actor(ClaimsPrincipal user)
{
    var identifiers = user.FindAll("sub").ToArray();
    if (identifiers.Length != 1 || user.HasClaim(c => c.Type == "nameid" || c.Type == ClaimTypes.NameIdentifier)) return null;
    var id = identifiers[0].Value;
    return string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Any(char.IsControl) ? null : id;
}

// Preserve accepted role spellings after disabling automatic claim mapping.
static bool IsAdmin(ClaimsPrincipal user) => user.HasClaim(c =>
    (c.Type == "role" || c.Type == "roles" || c.Type == ClaimTypes.Role) && c.Value == "admin");

public partial class Program { }
