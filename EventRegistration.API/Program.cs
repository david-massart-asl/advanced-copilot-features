using EventRegistration.API.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var uiApiKey = builder.Configuration["RateLimiting:UiApiKey"];
var uiPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:UiPermitLimit") ?? 6000;
if (uiPermitLimit <= 0)
    throw new InvalidOperationException("RateLimiting:UiPermitLimit must be positive.");
if (uiApiKey is not null)
{
    Span<byte> keyBytes = stackalloc byte[32];
    if (!Convert.TryFromBase64String(uiApiKey, keyBytes, out var bytesWritten) ||
        bytesWritten != keyBytes.Length || Convert.ToBase64String(keyBytes) != uiApiKey)
        throw new InvalidOperationException("RateLimiting:UiApiKey must be a base64-encoded 32-byte key.");
}
var uiApiKeyBytes = uiApiKey is null ? null : Encoding.ASCII.GetBytes(uiApiKey);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        var candidate = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? Encoding.UTF8.GetBytes(authorization["Bearer ".Length..])
            : Array.Empty<byte>();
        var isUi = uiApiKeyBytes is not null && CryptographicOperations.FixedTimeEquals(uiApiKeyBytes, candidate);
        var partition = isUi ? "ui" : $"ip:{context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown"}";
        var permitLimit = isUi ? uiPermitLimit : 60;
        return RateLimitPartition.GetFixedWindowLimiter(
            partition,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

// Configure DbContext - use InMemory for testing
builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (builder.Environment.IsEnvironment("Testing"))
    {
        options.UseInMemoryDatabase("TestDb");
    }
    else
    {
        options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")
            ?? "Server=(localdb)\\mssqllocaldb;Database=EventRegistration;Trusted_Connection=true;");
    }
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseRateLimiter();

app.UseAuthorization();
app.MapControllers();

app.Run();

// Make Program class accessible to tests
public partial class Program { }
