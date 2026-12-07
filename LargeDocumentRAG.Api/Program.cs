using LargeDocumentRAG.Api.Configuration;
using LargeDocumentRAG.Api.Services;
using LargeDocumentRAG.Services;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http.Features;
using LargeDocumentRAG.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using LargeDocumentRAG.Api.Security;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using LargeDocumentRAG.Api.Models;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<RagOptions>()
    .Bind(builder.Configuration.GetSection(RagOptions.SectionName))
    .Validate(options => Uri.TryCreate(options.OllamaUrl, UriKind.Absolute, out _),
        "Rag:OllamaUrl must be an absolute URI.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ChatModel),
        "Rag:ChatModel must be specified.")
    .Validate(options => options.TopK > 0, "Rag:TopK must be greater than zero.")
    .Validate(options => options.NumPredict > 0, "Rag:NumPredict must be greater than zero.")
    .Validate(options => options.NumThread >= 0, "Rag:NumThread must not be negative.")
    .Validate(options => options.MaxConcurrentOllamaRequests > 0, "Rag:MaxConcurrentOllamaRequests must be greater than zero.")
    .Validate(options => options.WarmupTimeoutSeconds > 0, "Rag:WarmupTimeoutSeconds must be greater than zero.")
    .ValidateOnStart();

builder.Services.AddOptions<AuthenticationOptions>()
    .Bind(builder.Configuration.GetSection(AuthenticationOptions.SectionName))
    .Validate(options =>
            Uri.TryCreate(options.Issuer, UriKind.Absolute, out Uri? issuer) &&
            (builder.Environment.IsDevelopment() || issuer.Scheme == Uri.UriSchemeHttps),
        "Authentication:Issuer must be an absolute URI and use HTTPS outside Development.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.Audience),
        "Authentication:Audience must be configured.")
    .Validate(options => IsValidSigningKey(options.SigningKey),
        "Authentication:SigningKey must be Base64 containing at least 32 cryptographically random bytes.")
    .Validate(options => options.AccessTokenMinutes is > 0 and <= 30,
        "Authentication:AccessTokenMinutes must be between 1 and 30.")
    .Validate(options => options.RefreshTokenDays is > 0 and <= 30,
        "Authentication:RefreshTokenDays must be between 1 and 30.")
    .Validate(options =>
        string.Equals(options.RefreshTokenSameSite, "Strict", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(options.RefreshTokenSameSite, "Lax", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(options.RefreshTokenSameSite, "None", StringComparison.OrdinalIgnoreCase),
        "Authentication:RefreshTokenSameSite must be Strict, Lax, or None.")
    .ValidateOnStart();
builder.Services.AddOptions<DatabaseOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseOptions.SectionName));
string? postgresConnection = builder.Configuration.GetConnectionString("Postgres")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");
if (string.IsNullOrWhiteSpace(postgresConnection))
    throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
builder.Services.AddDbContext<RagDbContext>(options => options.UseNpgsql(postgresConnection, npgsql => npgsql.UseVector()));
builder.Services.Configure<FormOptions>(options =>
{
    long maxUploadBytes = builder.Configuration.GetValue<long>("Documents:MaxUploadBytes", 25 * 1024 * 1024);
    options.MultipartBodyLengthLimit = maxUploadBytes;
});
builder.Services.AddOptions<DocumentOptions>()
    .Bind(builder.Configuration.GetSection(DocumentOptions.SectionName))
    .Validate(options => options.MaxUploadBytes > 0, "Documents:MaxUploadBytes must be greater than zero.")
    .Validate(options => options.ChunkSize > options.ChunkOverlap && options.ChunkOverlap >= 0,
        "Documents:ChunkSize must be greater than Documents:ChunkOverlap and overlap cannot be negative.")
    .ValidateOnStart();

builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddSingleton<IAuthorizationHandler, TenantAuthorizationHandler>();
builder.Services.AddScoped<IPasswordHasher<AuthUserEntity>, PasswordHasher<AuthUserEntity>>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Authentication:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Authentication:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(builder.Configuration["Authentication:SigningKey"]!)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Email,
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization(options =>
    options.AddPolicy("TenantAccess", policy =>
        policy.RequireAuthenticatedUser().AddRequirements(new TenantRequirement())));
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgresql");
builder.Services.AddOpenApi();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Angular", policy =>
        policy.WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:4200"])
            .AllowCredentials()
            .AllowAnyHeader()
            .AllowAnyMethod());
});
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddHttpClient("Ollama", (serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<RagOptions>>().Value;
    client.BaseAddress = new Uri(options.OllamaUrl);
    client.Timeout = TimeSpan.FromMinutes(5);
});

builder.Services.AddScoped<LargeDocumentRAG.Api.Services.VectorStoreService>();
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<RagOptions>>().Value;
    return new OllamaEmbeddingProvider(
        serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("Ollama"),
        options.EmbeddingModel,
        options.KeepAlive);
});
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<RagOptions>>().Value;
    return new OllamaChatService(
        serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("Ollama"),
        options.ChatModel,
        options.KeepAlive,
        options.NumPredict,
        options.NumThread,
        options.MaxConcurrentOllamaRequests,
        message => serviceProvider.GetRequiredService<ILogger<OllamaChatService>>().LogInformation("{OllamaEvent}", message));
});
builder.Services.AddSingleton<IEmbeddingProvider>(serviceProvider =>
    serviceProvider.GetRequiredService<OllamaEmbeddingProvider>());
builder.Services.AddSingleton<PdfReaderService>();
builder.Services.AddSingleton<TextChunkingService>();
builder.Services.AddScoped<DocumentManagementService>();
builder.Services.AddSingleton<OllamaReadinessState>();
builder.Services.AddHostedService<OllamaWarmupService>();
builder.Services.AddScoped<RagChatService>();
builder.Services.AddScoped<DatabaseInitializer>();
builder.Services.AddHostedService<DocumentIndexingWorker>();

var app = builder.Build();

_ = app.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value;

using (IServiceScope scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(app.Lifetime.ApplicationStopping);

app.UseExceptionHandler(exceptionApp =>
{
    exceptionApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new
        {
            title = "An unexpected error occurred.",
            status = StatusCodes.Status500InternalServerError,
            traceId = context.TraceIdentifier
        });
    });
});

if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

app.UseCors("Angular");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapControllers();
app.MapHealthChecks("/health/database");

app.Run();

static bool IsValidSigningKey(string? signingKey)
{
    if (string.IsNullOrWhiteSpace(signingKey))
        return false;
    try
    {
        return Convert.FromBase64String(signingKey).Length >= 32;
    }
    catch (FormatException)
    {
        return false;
    }
}
