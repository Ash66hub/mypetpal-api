using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using mypetpal.Data.Content;
using mypetpal.dbContext;
using mypetpal.Services;
using mypetpal.Services.Contracts;
using Microsoft.OpenApi.Models;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using mypetpal.Hubs;
using mypetpal.Models;
using mypetpal.MinimalApiEndpoints;
using mypetpal.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;


var builder = WebApplication.CreateBuilder(args);


// Load configuration based on the environment before building the app.
builder.Configuration
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile(
        $"appsettings.{builder.Environment.EnvironmentName}.json",
        optional: true,
        reloadOnChange: true)
    .AddEnvironmentVariables();

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>()?
    .Where(o => !string.IsNullOrWhiteSpace(o))
    .ToList() ?? new List<string> { "https://mypetpal.aswanth.net" };

if (builder.Environment.IsDevelopment() && !allowedOrigins.Contains("http://localhost:4200", StringComparer.OrdinalIgnoreCase))
{
    allowedOrigins.Add("http://localhost:4200");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors",
        policy =>
        {
            policy.WithOrigins(allowedOrigins.ToArray())
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("RateLimiter");
        logger.LogWarning(
            "Rate limit rejected request: {Method} {Path}",
            context.HttpContext.Request.Method,
            context.HttpContext.Request.Path.Value);
        return ValueTask.CompletedTask;
    };

    static string GetClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetClientIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("password-reset", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetClientIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0
            }));
});

// Add services to the container.
var connection = builder.Configuration.GetConnectionString("DefaultConnection");

// Register ApplicationDbContext with dependency injection
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connection));

// Add controllers for API
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSignalR();
builder.Services.AddMemoryCache();

// Add Swagger services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MyPetPal-Api",
        Version = "v1"
    });

    // Define the BearerAuth scheme
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Enter JWT with Bearer prefix in this format: Bearer {token}",
        Name = "Authorization",  
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    // Apply Bearer token globally
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
});

// Register Services so that they can be injected as needed
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IEmailService, SmtpEmailService>();
builder.Services.AddSingleton<IPasswordResetCodeStore, PasswordResetCodeStore>();
builder.Services.AddScoped<IProfilePictureStorageService, ProfilePictureStorageService>();
builder.Services.AddScoped<IPetService, PetService>();
builder.Services.AddScoped<IDecorService, DecorService>();
builder.Services.AddScoped<IUserSettingsService, UserSettingsService>();
builder.Services.AddSingleton(GameCatalog.Create());
builder.Services.AddScoped<IProgressService, ProgressService>();
builder.Services.AddScoped<IExperienceService, ExperienceService>();
builder.Services.AddScoped<MiniGameExperienceLimit>();
builder.Services.AddScoped<IFriendshipService, FriendshipService>();
builder.Services.AddHostedService<PlayerExperienceWorker>();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<HubConnections>();

// JWT Authorization
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            IssuerSigningKey = new SymmetricSecurityKey(JwtKey.Read(builder.Configuration))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // Health checks and sign-in must not depend on a token, or on the database to check one
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null)
                {
                    context.NoResult();
                    return Task.CompletedTask;
                }

                // Browsers can't set headers on WebSockets, so SignalR sends the token in the query
                var path = context.HttpContext.Request.Path;
                var token = context.Request.Query["access_token"].ToString();
                if (token.Length > 0 && (path.StartsWithSegments("/socialHub") || path.StartsWithSegments("/gameHub")))
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("JwtAuth");
                var userId = context.Principal.GetUserId();
                if (userId == null)
                {
                    logger.LogWarning(
                        "JWT rejected: missing userId claim on {Path}",
                        context.HttpContext.Request.Path.Value);
                    context.Fail("The token does not identify a user.");
                    return;
                }

                var services = context.HttpContext.RequestServices;
                var passwordHash = await services.GetRequiredService<ApplicationDbContext>().Users
                    .AsNoTracking()
                    .Where(u => u.UserId == userId)
                    .Select(u => u.Password)
                    .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                var stamp = context.Principal?.FindFirst(TokenService.StampClaim)?.Value;
                if (passwordHash == null)
                {
                    logger.LogWarning(
                        "JWT rejected: user not found for UserId={UserId} on {Path}",
                        userId.Value,
                        context.HttpContext.Request.Path.Value);
                    context.Fail("The session is no longer valid.");
                    return;
                }

                if (!services.GetRequiredService<TokenService>().IsStampValid(userId.Value, passwordHash, stamp))
                {
                    logger.LogWarning(
                        "JWT rejected: invalid security stamp for UserId={UserId} on {Path}",
                        userId.Value,
                        context.HttpContext.Request.Path.Value);
                    context.Fail("The session is no longer valid.");
                }
            },
            OnAuthenticationFailed = context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("JwtAuth");
                logger.LogWarning(
                    "JWT authentication failed on {Path}: {ErrorType} - {Reason}",
                    context.HttpContext.Request.Path.Value,
                    context.Exception.GetType().Name,
                    context.Exception.Message);
                return Task.CompletedTask;
            },
            OnChallenge = context =>
            {
                if (context.AuthenticateFailure != null || !string.IsNullOrEmpty(context.Error))
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("JwtAuth");
                    logger.LogWarning(
                        "JWT challenge issued on {Path}: error={Error}, failure={FailureType}",
                        context.HttpContext.Request.Path.Value,
                        context.Error ?? "(none)",
                        context.AuthenticateFailure?.GetType().Name ?? "(none)");
                }
                return Task.CompletedTask;
            }
        };
    });
   
 

builder.Services.AddAuthorization(options =>
{
    // Endpoints need a signed-in user unless they opt out with AllowAnonymous
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

var app = builder.Build();

// Fail the deploy, rather than the first request, if the signing key is unusable
JwtKey.Read(app.Configuration);

app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("UnhandledException");
        // Log Path only (never QueryString, which carries SignalR access_token).
        logger.LogError(
            ex,
            "Unhandled exception on {Method} {Path} (TraceId={TraceId})",
            context.Request.Method,
            context.Request.Path.Value,
            context.TraceIdentifier);
        throw;
    }
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseRouting();
app.UseCors("AppCors");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<SocialHub>("/socialHub");
app.MapHub<GameHub>("/gameHub");
app.MapSocialEndpoints();

// This allows both standard browser (GET) and pings (HEAD)
app.MapMethods("/health", new[] { "GET", "HEAD" }, () => Results.Ok("Healthy"))
    .AllowAnonymous();

// DB migration.
if (app.Environment.IsProduction()) 
{
    using (var scope = app.Services.CreateScope())
    {
        var startupLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        startupLogger.LogInformation("Applying database migrations...");
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.Migrate();
        startupLogger.LogInformation("Database migrations applied.");
    }
}

app.Logger.LogInformation("MyPetPal API starting in {Environment} mode.", app.Environment.EnvironmentName);
app.Run();
