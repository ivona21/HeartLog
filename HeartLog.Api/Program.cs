using HeartLog.Api.DTOs;
using HeartLog.Api.Errors;
using HeartLog.BLL;
using HeartLog.BLL.Interfaces;
using HeartLog.DAL.Data;
using HeartLog.DAL.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

using HeartLog.Api.Middleware;
using HeartLog.Api.OpenApi;
using HeartLog.BLL.Models.Auth;
using HeartLog.BLL.Services.Auth;
using HeartLog.DAL.Seeding;
using HeartLog.DAL.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Text.Json.Serialization;

DotNetEnv.Env.Load();
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddEnvironmentVariables();
// Validate bundled legal bytes before migrations, background services, or requests.
HeartLog.BLL.Models.Agreements.LegalReleaseLoader.VerifyHistoricalSnapshots(
    Path.Combine(AppContext.BaseDirectory, "legal", "history"));
var legalRelease = HeartLog.BLL.Models.Agreements.LegalReleaseLoader.Load(
    Path.Combine(AppContext.BaseDirectory, "legal", "legal-release.json"),
    Path.Combine(AppContext.BaseDirectory, "legal", "shared"),
    publicationReady: HeartLog.BLL.Models.Agreements.LegalReleasePolicy.RequiresPublication(
        builder.Environment.IsDevelopment(),
        builder.Configuration["IS_PULL_REQUEST"],
        builder.Configuration["LEGAL_RELEASE_MODE"]));
builder.Services.AddSingleton(legalRelease);
// Construct before migrations or hosted services run: invalid/missing keys fail startup.
var entryEncryption = new HeartLog.BLL.Services.Encryption.EntryEncryption(
    builder.Environment.IsDevelopment()
        ? builder.Configuration["EntryEncryption:Keys:v1"]
        : File.ReadAllText("/etc/secrets/heartlog-entry-v1").Trim());
builder.Services.AddSingleton(entryEncryption);

var supabaseSettings = builder.Configuration.GetSection("Supabase");
var supabaseProjectUrl = supabaseSettings["ProjectUrl"]
                         ?? throw new InvalidOperationException("Supabase project URL is missing.");
var supabaseIssuer = $"{supabaseProjectUrl.TrimEnd('/')}/auth/v1";
var supabaseJwksUri = $"{supabaseIssuer}/.well-known/jwks.json";
var supabaseAudience = supabaseSettings["JwtAudience"] ?? "authenticated";

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value!.Errors.Select(e => e.ErrorMessage).ToArray()
                );

            var errorResponse = new ErrorResponse
            {
                Code = ApiErrorCode.ValidationFailed,
                Message = ApiErrorMessages.ValidationFailed,
                Errors = errors,
                TraceId = context.HttpContext.TraceIdentifier
            };

            return new BadRequestObjectResult(errorResponse);
        };
    });
builder.Services.AddHttpClient();
builder.Services.AddOptions<HeartLog.BLL.Models.Email.EmailSettings>()
    .Bind(builder.Configuration.GetSection("Email"))
    .Validate(s => !s.Enabled || (!string.IsNullOrWhiteSpace(s.ApiKey)
        && System.Net.Mail.MailAddress.TryCreate(s.FromAddress, out _)),
        "Enabled email delivery requires Email:ApiKey and a valid Email:FromAddress.")
    .ValidateOnStart();
builder.Services.AddHttpClient<IEmailService, HeartLog.BLL.Services.Email.ResendEmailService>(client =>
    client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<IEmailOutboxRepository, EmailOutboxRepository>();
builder.Services.AddScoped<IEmailOutboxService, HeartLog.BLL.Services.Email.EmailOutboxService>();
builder.Services.AddHostedService<HeartLog.Api.Services.EmailOutboxWorker>();
builder.Services.AddHostedService<HeartLog.Api.Services.AccountDeletionWorker>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IEmotionService, EmotionService>();
builder.Services.AddScoped<IEmotionEntryService, EmotionEntryService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IEmotionsRepository, EmotionsRepository>();
builder.Services.AddScoped<IEmotionEntriesRepository, EmotionEntriesRepository>();
builder.Services.AddScoped<EmotionSeeder>();
builder.Services.AddScoped<IExternalAuthService, SupabaseAuthService>();
builder.Services.AddScoped<IAgreementRepository, AgreementRepository>();
builder.Services.Configure<HeartLog.BLL.Models.Agreements.LegalSettings>(builder.Configuration.GetSection("Legal"));
builder.Services.AddScoped<IAgreementService, HeartLog.BLL.Services.AgreementService>();
builder.Services.AddScoped<IRegistrationAgreementService, HeartLog.BLL.Services.RegistrationAgreementService>();
builder.Services.AddScoped<HeartLog.Api.Services.JournalConsentFilter>();
builder.Services.AddScoped<IJournalConsentService, HeartLog.BLL.Services.JournalConsentService>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "HeartLog API", Version = "v1" });
    c.EnableAnnotations();
    c.SupportNonNullableReferenceTypes();
    c.SchemaFilter<ApiErrorCodeSchemaFilter>();

    var xmlCommentsPath = Path.Combine(AppContext.BaseDirectory, "HeartLog.Api.xml");
    if (File.Exists(xmlCommentsPath))
    {
        c.IncludeXmlComments(xmlCommentsPath);
    }

    // JWT Authentication setup
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Example: \"Bearer {token}\"",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer"
    });
    c.OperationFilter<AuthorizeOperationFilter>();
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                       ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
            supabaseJwksUri,
            new JsonWebKeySetConfigurationRetriever());
        options.AutomaticRefreshInterval = TimeSpan.FromMinutes(10);
        options.RefreshInterval = TimeSpan.FromMinutes(5);
        options.RefreshOnIssuerKeyNotFound = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = supabaseIssuer,
            ValidateAudience = true,
            ValidAudience = supabaseAudience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = ["ES256"]
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                try
                {
                    await context.HttpContext.RequestServices.GetRequiredService<ICurrentUserService>()
                        .GetCurrentUserAsync(context.Principal!, context.HttpContext.RequestAborted);
                }
                catch (UnauthorizedAccessException)
                {
                    // Allow a pending user's duplicate delete request to reach the idempotent service.
                    var endpoint = context.HttpContext.GetEndpoint();
                    var action = endpoint?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>();
                    if (action?.ControllerTypeInfo.AsType() != typeof(HeartLog.Api.Controllers.AuthController)
                        || action.ActionName != nameof(HeartLog.Api.Controllers.AuthController.DeleteCurrentUser))
                        context.Fail("Authenticated user could not be resolved.");
                }
            },
            OnChallenge = async context =>
            {
                if (context.Response.HasStarted)
                {
                    return;
                }

                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";

                var response = ApiErrorFactory.Create(
                    ApiErrorCode.Unauthorized,
                    context.HttpContext.TraceIdentifier);

                await context.Response.WriteAsJsonAsync(response);
            }
        };
    });

var configuredFrontendBaseUrl = builder.Configuration["Frontend:BaseUrl"];
var allowedCorsOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .GetChildren()
    .Select(origin => origin.Value)
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Select(origin => origin!)
    .ToArray();

if (allowedCorsOrigins.Length == 0)
{
    allowedCorsOrigins =
    [
        "http://localhost:5173",
        "http://localhost:5001",
        "https://app.heartlog.me",
        "https://v0-heart-log-calm-fee5obmca-ivonas-projects-17db0703.vercel.app",
        "https://heart-log-calm.vercel.app",
        "https://71eb8564-b79f-4920-af09-9cd6317e6a88-00-1cgns8l1wsjzo.picard.replit.dev",
        "https://replit.com"
    ];
}

// TEMPORARY PREVIEW ORIGIN: remove before merging this branch.
allowedCorsOrigins = allowedCorsOrigins
    .Append("https://feature-integration-heartlog.ivonamalekovic.workers.dev")
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

if (!string.IsNullOrWhiteSpace(configuredFrontendBaseUrl))
{
    allowedCorsOrigins = allowedCorsOrigins
        .Append(configuredFrontendBaseUrl.TrimEnd('/'))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowV0Frontend", policy =>
    {
        policy.WithOrigins(allowedCorsOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});


// Add services
builder.Services.AddAuthorization();

builder.Services.AddOptions<SupabaseSettings>()
    .Bind(builder.Configuration.GetSection("Supabase"))
    .Validate(s => !string.IsNullOrWhiteSpace(s.SecretKey), "Supabase admin SecretKey is required for account deletion.")
    .ValidateOnStart();

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(80);
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var emotionSeeder = scope.ServiceProvider.GetRequiredService<EmotionSeeder>();

    await dbContext.Database.MigrateAsync();
    await emotionSeeder.SeedAsync();
}

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseCors("AllowV0Frontend");
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "My API V1");
        c.RoutePrefix = string.Empty; // serves Swagger UI at root "/"
    });
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok("healthy"))
    .AllowAnonymous()
    .ExcludeFromDescription();
app.MapGet("/", () => "HeartLog API is running 🚀")
    .ExcludeFromDescription();
if (app.Environment.IsDevelopment())
{
    app.MapGet("/test-supabase", async (IExternalAuthService authService) =>
    {
        await authService.TestConnectionAsync();
        return Results.Ok("Supabase connection successful!");
    })
    .ExcludeFromDescription();
}

app.MapControllers();
app.Run();

public sealed class JsonWebKeySetConfigurationRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        string address,
        IDocumentRetriever retriever,
        CancellationToken cancel)
    {
        var json = await retriever.GetDocumentAsync(address, cancel);
        var keySet = new JsonWebKeySet(json);
        var configuration = new OpenIdConnectConfiguration();

        foreach (var key in keySet.GetSigningKeys())
        {
            configuration.SigningKeys.Add(key);
        }

        return configuration;
    }
}
