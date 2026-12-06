
using BrightSmileDEntal.Data;
using BrightSmileDEntal.Errors;
using BrightSmileDEntal.Health;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using BrightSmileDEntal.Security;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using BrightSmileDEntal.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// Enable OTLP export only when a destination is configured (e.g. Render).
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService(
            builder.Configuration["OTEL_SERVICE_NAME"] ?? "brightsmile-dental-api"))
        .WithMetrics(metrics => metrics
            .AddAspNetCoreInstrumentation()
            .AddRuntimeInstrumentation()
            .AddOtlpExporter())
        .WithTracing(tracing => tracing
            .AddAspNetCoreInstrumentation(options =>
            {
                // Do not export traces for authentication endpoints.
                options.Filter = context =>
                    !context.Request.Path.StartsWithSegments("/api/Auth");
                options.RecordException = false;
            })
            .AddProcessor(new TelemetryPrivacyProcessor())
            .AddOtlpExporter())
        .WithLogging(logging => logging.AddOtlpExporter());

    // Export only explicitly structured operational events, not arbitrary framework logs.
    builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(
        (category, level) => category == "BrightSmileDEntal.Observability"
            && level >= LogLevel.Information);
}

builder.Services.AddControllers(options => options.Filters.Add<ApiProblemMetadataFilter>());
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthRateLimits.Login, _ => AuthRateLimits.Partition(60));
    options.AddPolicy(AuthRateLimits.Register, _ => AuthRateLimits.Partition(20));
    options.AddPolicy(AuthRateLimits.ForgotPassword, _ => AuthRateLimits.Partition(10));
    options.AddPolicy(AuthRateLimits.ResetPassword, _ => AuthRateLimits.Partition(20));
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers["Retry-After"] =
                Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await ApiErrors.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, cancellationToken);
    };
});

// Configure PostgreSQL persistence through Entity Framework Core.
var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Database connection string 'DefaultConnection' is missing.");
}

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseReadinessCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));

builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<EmailService>();

// Allow requests from the local Angular application and deployed frontend.
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngularApp", policy =>
    {
        policy
            .WithOrigins(
                "http://localhost:4200",
                "https://brightsmiledentalfrontend.netlify.app")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// Validate required JWT settings before initializing authentication.
var jwtKey = builder.Configuration["Jwt:Key"];
var jwtIssuer = builder.Configuration["Jwt:Issuer"];
var jwtAudience = builder.Configuration["Jwt:Audience"];

if (string.IsNullOrWhiteSpace(jwtKey))
{
    throw new InvalidOperationException(
        "JWT signing key is missing from configuration.");
}

if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "JWT signing key must contain at least 32 bytes.");
}

if (string.IsNullOrWhiteSpace(jwtIssuer))
{
    throw new InvalidOperationException(
        "JWT issuer is missing from configuration.");
}

if (string.IsNullOrWhiteSpace(jwtAudience))
{
    throw new InvalidOperationException(
        "JWT audience is missing from configuration.");
}

// Enforce token signature, issuer, audience and expiration validation.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,

            ValidateAudience = true,
            ValidAudience = jwtAudience,

            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey))
        };
    });

builder.Services.AddAuthorization();

// Generate the OpenAPI specification used by Swagger UI and Scalar.
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    var xmlFile = $"{typeof(Program).Assembly.GetName().Name}.xml";
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, xmlFile));

    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "BrightSmile Dental API",
        Version = "v1",
        Description =
            "REST API for dental practice management, " +
            "including authentication, appointments, " +
            "dental services, dentist management and reporting."
    });

    // Define JWT bearer authentication for documented API operations.
    options.AddSecurityDefinition(
        "Bearer",
        new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description =
                "Enter the JWT token obtained from /api/Auth/login."
        });

    options.AddSecurityRequirement(document =>
        new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecuritySchemeReference(
                    "Bearer",
                    document),
                new List<string>()
            }
        });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    try
    {
        using var scope = app.Services.CreateScope();

        var context = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        // Apply schema changes and seed development accounts.
        await context.Database.MigrateAsync();
        await DbSeeder.SeedDemoUsersAsync(context, app.Logger);
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(
            ex,
            "Database migration or demo user seeding failed.");

        throw;
    }
}

// API documentation is enabled in development unless explicitly configured.
var documentationEnabled =
    builder.Configuration.GetValue<bool?>("ApiDocumentation:Enabled")
    ?? app.Environment.IsDevelopment();

if (documentationEnabled)
{
    // Serve the OpenAPI document consumed by both documentation interfaces.
    app.UseSwagger();

    if (app.Environment.IsDevelopment())
    {
        // Keep Swagger UI restricted to the development environment.
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint(
                "/swagger/v1/swagger.json",
                "BrightSmile Dental API v1");

            options.DocumentTitle =
                "BrightSmile Dental - Swagger UI";
        });
    }

    // Expose Scalar as the API reference when documentation is enabled.
    app.MapScalarApiReference("/api-docs", options =>
    {
        options
            .WithTitle("BrightSmile Dental API")
            .WithOpenApiRoutePattern(
                "/swagger/{documentName}/swagger.json")
            .ForceDarkMode();
    });
}

// Render probes the container over HTTP; only the non-sensitive health paths bypass redirect.
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"),
    branch => branch.UseHttpsRedirection());

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (context.Request.Path.StartsWithSegments("/api/Auth"))
                context.Response.Headers["Cache-Control"] = "no-store";
            return Task.CompletedTask;
        });
    }
    await next();
});
app.UseRouting();

if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    var operationalLogger = app.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("BrightSmileDEntal.Observability");

    app.Lifetime.ApplicationStarted.Register(() =>
        operationalLogger.LogInformation("BrightSmileDental API started"));

    app.Use(async (context, next) =>
    {
        var start = Stopwatch.GetTimestamp();
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
            ?? "unmatched";
        var failed = false;
        try
        {
            await next();
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            var status = failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;
            // Successful recurring hosting probes are already covered by metrics and traces.
            if (!context.Request.Path.StartsWithSegments("/health") || status >= 400)
            {
                var level = status >= 500 ? LogLevel.Error
                    : status >= 400 ? LogLevel.Warning : LogLevel.Information;
                operationalLogger.Log(level,
                    "HTTP {Method} {Route} completed with {StatusCode} in {DurationMs} ms",
                    context.Request.Method, route, status,
                    Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2));
            }
        }
    });
}

app.UseCors("AllowAngularApp");

// Keep CORS headers on error responses; preserve existing non-empty error bodies.
app.UseExceptionHandler();
app.UseStatusCodePages(async context =>
{
    var http = context.HttpContext;
    if (http.Request.Path.StartsWithSegments("/api"))
        await ApiErrors.WriteAsync(http, http.Response.StatusCode, http.RequestAborted);
});

// Authenticate requests before evaluating endpoint authorization policies.
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous().ExcludeFromDescription();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous().ExcludeFromDescription();

app.MapControllers();

app.Run();

// Expose the entry point to the ASP.NET Core integration test host.
public partial class Program { }

// Keep route templates for diagnostics without exporting raw paths or client identifiers.
internal sealed class TelemetryPrivacyProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        foreach (var key in new[]
        {
            "url.path", "url.query", "url.full", "http.target", "http.url",
            "client.address", "network.peer.address", "net.peer.ip",
            "http.client_ip", "user_agent.original", "http.user_agent"
        })
        {
            activity.SetTag(key, null);
        }

        var route = activity.GetTagItem("http.route") as string;
        var method = activity.GetTagItem("http.request.method") as string ?? "HTTP";
        activity.DisplayName = string.IsNullOrWhiteSpace(route) ? method : $"{method} {route}";
    }
}
