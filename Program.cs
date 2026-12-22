using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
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


var builder = WebApplication.CreateBuilder(args);


// Allow CORS for now. Later limit by appUrl
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll",
        policy =>
        {
            policy.AllowAnyHeader() 
                  .AllowAnyMethod()
                  .SetIsOriginAllowed(_ => true) // Required for SignalR with allow credentials
                  .AllowCredentials(); 
        });
});

// Load configuration based on the environment before building the app.
builder.Configuration
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile(
        $"appsettings.{builder.Environment.EnvironmentName}.json",
        optional: true,
        reloadOnChange: true)
    .AddEnvironmentVariables();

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
builder.Services.AddScoped<IExperienceService, ExperienceService>();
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
                var userId = context.Principal.GetUserId();
                if (userId == null)
                {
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
                if (passwordHash == null
                    || !services.GetRequiredService<TokenService>().IsStampValid(userId.Value, passwordHash, stamp))
                {
                    context.Fail("The session is no longer valid.");
                }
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

app.UseSwagger();
app.UseSwaggerUI();

app.UseRouting();
app.UseCors("AllowAll");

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
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.Migrate();
    }
}

app.Run();
