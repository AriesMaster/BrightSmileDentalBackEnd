using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using BrightSmileDEntal.Constants;
using BrightSmileDEntal.Data;
using BrightSmileDEntal.DTOs.Appointment;
using BrightSmileDEntal.Models;
using BrightSmileDEntal.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace BrightSmileDEntal.Tests;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    public WebApplicationFactory<Program> App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? throw new InvalidOperationException("Set an explicit local brightsmile_test connection string.");
        RequireTestDatabase(connection);
        if (Environment.GetEnvironmentVariable("Jwt__Issuer") != "BrightSmileIntegrationTests" ||
            Environment.GetEnvironmentVariable("Jwt__Audience") != "BrightSmileIntegrationTests")
            throw new InvalidOperationException("Use the dedicated integration-test JWT configuration.");

        App = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Testing"));
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        RequireTestDatabase(db.Database.GetConnectionString()!);
        await db.Database.MigrateAsync();
    }

    private static void RequireTestDatabase(string connection)
    {
        var target = new NpgsqlConnectionStringBuilder(connection);
        if (target.Database != "brightsmile_test" ||
            (target.Host != "127.0.0.1" && target.Host != "localhost"))
            throw new InvalidOperationException("Integration tests require a dedicated loopback brightsmile_test database.");
    }

    public async Task DisposeAsync()
    {
        if (App is not null) await App.DisposeAsync();
    }

    public HttpClient Client(User? user = null)
    {
        var client = App.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        if (user is not null)
        {
            using var scope = App.Services.CreateScope();
            var jwt = scope.ServiceProvider.GetRequiredService<JwtService>().GenerateToken(user);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        }
        return client;
    }

    public async Task<T> Db<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}

[Trait("Category", "Integration")]
public class AppointmentApiIntegrationTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private const string Route = "/api/Appointments";
    private const string OldPassword = "Test-only-original-123!";
    private const string NewPassword = "Test-only-replacement-456!";

    private sealed record Scenario(User Patient, User OtherPatient, User Dentist,
        User OtherDentist, User Admin, int ServiceId, DateTime Slot)
    {
        public CreateAppointmentDto Booking(DateTime? date = null) => new()
        {
            DoctorId = Dentist.Id, ServiceId = ServiceId, AppointmentDate = date ?? Slot
        };
    }

    private Task<Scenario> Seed() => fixture.Db(async db =>
    {
        var suffix = Guid.NewGuid().ToString("N");
        var hash = BCrypt.Net.BCrypt.HashPassword(OldPassword, workFactor: 4);
        User NewUser(string name, string role) => new()
        {
            Email = $"{name}-{suffix}@example.invalid", Role = role, PasswordHash = hash
        };
        var patient = NewUser("patient", UserRoles.Patient);
        var other = NewUser("other", UserRoles.Patient);
        var dentist = NewUser("dentist", UserRoles.Dentist);
        var otherDentist = NewUser("other-dentist", UserRoles.Dentist);
        var admin = NewUser("admin", UserRoles.Admin);
        var service = new Service { Name = $"Test cleaning {suffix}", Description = "Synthetic", Price = 250m };
        db.Users.AddRange(patient, other, dentist, otherDentist, admin);
        db.Services.Add(service);
        await db.SaveChangesAsync();
        var slot = DateTime.UtcNow.Date.AddDays(7).AddHours(8);
        while (slot.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) slot = slot.AddDays(1);
        return new Scenario(patient, other, dentist, otherDentist, admin, service.Id, slot);
    });

    private async Task<AppointmentDto> Book(HttpClient client, Scenario data, DateTime? date = null)
    {
        using var response = await client.PostAsJsonAsync(Route, data.Booking(date));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AppointmentDto>())!;
    }

    [Fact]
    public async Task ConcurrentBookings_OnlyOneCommits()
    {
        var data = await Seed();
        using var first = fixture.Client(data.Patient);
        using var second = fixture.Client(data.OtherPatient);
        // Use the real database and independent HTTP request scopes.
        var responses = await Task.WhenAll(first.PostAsJsonAsync(Route, data.Booking()),
            second.PostAsJsonAsync(Route, data.Booking()));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await fixture.Db(db => db.Appointments.CountAsync(a => a.DoctorId == data.Dentist.Id)));
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact]
    public async Task ConflictOnReschedule_PreservesOriginalDate()
    {
        var data = await Seed();
        using var first = fixture.Client(data.Patient);
        using var second = fixture.Client(data.OtherPatient);
        var original = await Book(first, data);
        await Book(second, data, data.Slot.AddMinutes(30));
        using var response = await first.PutAsJsonAsync($"{Route}/{original.Id}",
            new { AppointmentDate = data.Slot.AddMinutes(30), AdditionalInfo = "must not persist" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var saved = await fixture.Db(db => db.Appointments.AsNoTracking().SingleAsync(a => a.Id == original.Id));
        Assert.Equal(data.Slot, saved.AppointmentDate);
        Assert.Null(saved.AdditionalInfo);
        Assert.Equal("Pending", saved.Status);
    }

    [Fact]
    public async Task Authorization_EnforcesRolesAndOwnership()
    {
        var data = await Seed();
        using var patient = fixture.Client(data.Patient);
        using var stranger = fixture.Client(data.OtherPatient);
        using var dentist = fixture.Client(data.Dentist);
        using var otherDentist = fixture.Client(data.OtherDentist);
        using var admin = fixture.Client(data.Admin);
        using var anonymous = fixture.Client();
        var booking = await Book(patient, data);
        var url = $"{Route}/{booking.Id}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherDentist.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await patient.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await dentist.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await patient.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dentist.PostAsJsonAsync(Route, data.Booking())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PatchAsync(url + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherDentist.PatchAsJsonAsync(url + "/status", new { Status = "Confirmed" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await patient.PatchAsJsonAsync(url + "/status", new { Status = "Confirmed" })).StatusCode);
        Assert.Equal("Pending", await fixture.Db(db => db.Appointments.Where(a => a.Id == booking.Id).Select(a => a.Status).SingleAsync()));
    }

    [Fact]
    public async Task Lifecycle_ConfirmCancelAndReleaseSlot()
    {
        var data = await Seed();
        using var patient = fixture.Client(data.Patient);
        using var dentist = fixture.Client(data.Dentist);
        using var other = fixture.Client(data.OtherPatient);
        var booking = await Book(patient, data);
        var url = $"{Route}/{booking.Id}";
        Assert.Equal(HttpStatusCode.Conflict, (await dentist.PatchAsJsonAsync(url + "/status", new { Status = "Completed" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await dentist.PatchAsJsonAsync(url + "/status", new { Status = "Confirmed" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dentist.PatchAsJsonAsync(url + "/status", new { Status = "Completed" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await patient.PutAsJsonAsync(url, new { AppointmentDate = data.Slot.AddMinutes(30) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await patient.PatchAsync(url + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await patient.PatchAsync(url + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dentist.PatchAsJsonAsync(url + "/status", new { Status = "Confirmed" })).StatusCode);
        var replacement = await Book(other, data);
        Assert.NotEqual(booking.Id, replacement.Id);
        Assert.Equal("Cancelled", await fixture.Db(db => db.Appointments.Where(a => a.Id == booking.Id).Select(a => a.Status).SingleAsync()));
    }

    [Fact]
    public async Task PasswordReset_ExpiresAndInvalidatesToken()
    {
        var data = await Seed();
        var token = Guid.NewGuid().ToString("N");
        async Task SetExpiry(DateTime expiry) => await fixture.Db(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == data.Patient.Id);
            user.ResetToken = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            user.ResetTokenExpiry = expiry;
            return await db.SaveChangesAsync();
        });
        using var client = fixture.Client();
        var payload = new { Token = token, NewPassword };
        await SetExpiry(DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/Auth/reset-password", payload)).StatusCode);
        await SetExpiry(DateTime.UtcNow.AddMinutes(30));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/Auth/reset-password", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/Auth/reset-password", payload)).StatusCode);
        var user = await fixture.Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == data.Patient.Id));
        Assert.Null(user.ResetToken);
        Assert.Null(user.ResetTokenExpiry);
        Assert.True(BCrypt.Net.BCrypt.Verify(NewPassword, user.PasswordHash));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/Auth/login", new { user.Email, Password = OldPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/Auth/login", new { user.Email, Password = NewPassword })).StatusCode);
    }
    [Fact]
    public async Task ErrorResponses_PreserveAuthenticationHeadersAndReturnTraceMetadata()
    {
        var data = await Seed();
        using var anonymous = fixture.Client();
        using var patient = fixture.Client(data.Patient);
        using var unauthenticated = await anonymous.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Contains(unauthenticated.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
        await AssertError(unauthenticated, "UNAUTHENTICATED");
        using var forbidden = await patient.GetAsync(Route);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await AssertError(forbidden, "FORBIDDEN");
        using var missing = await anonymous.GetAsync("/api/nonexistent-error-test-route");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        await AssertError(missing, "NOT_FOUND");
    }

    [Fact]
    public async Task ValidationErrors_RetainFieldErrorsAndTraceMetadata()
    {
        var data = await Seed();
        using var patient = fixture.Client(data.Patient);
        using var response = await patient.PostAsJsonAsync(Route, new { DoctorId = 0, ServiceId = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_REQUEST", payload.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("traceId").GetString()));
        Assert.True(payload.GetProperty("errors").TryGetProperty("DoctorId", out _));
        Assert.True(payload.GetProperty("errors").TryGetProperty("ServiceId", out _));
        Assert.False(payload.TryGetProperty("message", out _));
    }

    [Fact]
    public async Task UnexpectedError_ReturnsSafeMessageAndPreservesCors()
    {
        // Register the throwing controller only in the derived test host.
        using var app = fixture.App.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddControllers().AddApplicationPart(typeof(TestFailureController).Assembly)));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add("Origin", "https://brightsmiledentalfrontend.netlify.app");
        using var response = await client.GetAsync("/api/test-failure");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("https://brightsmiledentalfrontend.netlify.app",
            response.Headers.GetValues("Access-Control-Allow-Origin"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(TestFailureController.InternalMarker, body);
        Assert.DoesNotContain("InvalidOperationException", body);
        await AssertError(response, "INTERNAL_ERROR");
    }


    [Fact]
    public async Task ConcurrentPasswordReset_OnlyOneRequestConsumesToken()
    {
        var data = await Seed();
        var token = Guid.NewGuid().ToString("N");
        await fixture.Db(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == data.Patient.Id);
            user.ResetToken = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            user.ResetTokenExpiry = DateTime.UtcNow.AddMinutes(30);
            return await db.SaveChangesAsync();
        });
        using var first = fixture.Client();
        using var second = fixture.Client();
        using var invalid = await first.PostAsJsonAsync("/api/Auth/reset-password", new { Token = token, NewPassword = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var oversized = await first.PostAsJsonAsync("/api/Auth/reset-password", new { Token = token, NewPassword = new string('a', 73) });
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/Auth/reset-password", new { Token = token, NewPassword }),
            second.PostAsJsonAsync("/api/Auth/reset-password", new { Token = token, NewPassword }));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact]
    public async Task DemoPasswordRecovery_DoesNotIssueOrConsumeToken()
    {
        const string email = "patient@brightsmile.com";
        var token = Guid.NewGuid().ToString("N");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await fixture.Db(async db =>
        {
            Assert.False(await db.Users.AnyAsync(u => u.Email == email),
                "Reserved demo fixture already exists; use a clean isolated test database.");
            db.Users.Add(new User
            {
                Email = email, Role = UserRoles.Patient,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(OldPassword, workFactor: 4),
                ResetToken = hash, ResetTokenExpiry = DateTime.UtcNow.AddMinutes(30)
            });
            return await db.SaveChangesAsync();
        });
        try
        {
            using var client = fixture.Client();
            using var reserved = await client.PostAsJsonAsync("/api/Auth/forgot-password", new { Email = email });
            using var unknown = await client.PostAsJsonAsync("/api/Auth/forgot-password", new { Email = Guid.NewGuid().ToString("N") + "@example.invalid" });
            Assert.Equal(HttpStatusCode.OK, reserved.StatusCode);
            Assert.Equal(await unknown.Content.ReadAsStringAsync(), await reserved.Content.ReadAsStringAsync());
            using var reset = await client.PostAsJsonAsync("/api/Auth/reset-password", new { Token = token, NewPassword });
            Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
            var stored = await fixture.Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
            Assert.Equal(hash, stored.ResetToken);
            Assert.True(BCrypt.Net.BCrypt.Verify(OldPassword, stored.PasswordHash));
        }
        finally
        {
            await fixture.Db(async db =>
            {
                var user = await db.Users.SingleAsync(u => u.Email == email);
                db.Users.Remove(user);
                return await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task AuthenticationRateLimit_Returns429AndSecurityHeaders()
    {
        using var app = fixture.App.WithWebHostBuilder(_ => { });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        for (var i = 0; i < 10; i++)
        {
            client.DefaultRequestHeaders.Remove("X-Forwarded-For");
            client.DefaultRequestHeaders.Add("X-Forwarded-For", $"198.51.100.{i + 1}");
            using var allowed = await client.PostAsJsonAsync("/api/Auth/forgot-password",
                new { Email = Guid.NewGuid().ToString("N") + "@example.invalid" });
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
        client.DefaultRequestHeaders.Remove("X-Forwarded-For");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.99");
        using var blocked = await client.PostAsJsonAsync("/api/Auth/forgot-password",
            new { Email = Guid.NewGuid().ToString("N") + "@example.invalid" });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        await AssertError(blocked, "RATE_LIMITED");
        Assert.Contains("nosniff", blocked.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains("DENY", blocked.Headers.GetValues("X-Frame-Options"));
        Assert.Contains("no-referrer", blocked.Headers.GetValues("Referrer-Policy"));
        Assert.True(blocked.Headers.CacheControl?.NoStore == true);
        Assert.True(blocked.Headers.RetryAfter is not null);
    }


    [Fact]
    public async Task Reporting_UsesSastDateBoundariesAndPreservesTotals()
    {
        var data = await Seed();
        // Use a fixed date far from ordinary appointment fixtures.
        var start = new DateTime(2040, 1, 17, 22, 0, 0, DateTimeKind.Utc);
        await fixture.Db(async db =>
        {
            Appointment Row(DateTime date, string status) => new()
            {
                PatientId = data.Patient.Id, DoctorId = data.Dentist.Id,
                ServiceId = data.ServiceId, AppointmentDate = date, Status = status
            };
            db.Appointments.AddRange(Row(start.AddMinutes(-1), "Completed"),
                Row(start, "Completed"), Row(start.AddHours(12), "Pending"),
                Row(start.AddDays(1), "Cancelled"));
            return await db.SaveChangesAsync();
        });
        try
        {
            using var admin = fixture.Client(data.Admin);
            using var patient = fixture.Client(data.Patient);
            const string url = "/api/Reports/overview?from=2040-01-18&to=2040-01-18";
            using var denied = await patient.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var response = await admin.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            var summary = result.GetProperty("summary");
            Assert.Equal(2, summary.GetProperty("totalAppointments").GetInt32());
            Assert.Equal(1, summary.GetProperty("completedAppointments").GetInt32());
            Assert.Equal(1, summary.GetProperty("pendingAppointments").GetInt32());
            Assert.Equal(1, summary.GetProperty("uniquePatients").GetInt32());
            Assert.Equal(250m, summary.GetProperty("estimatedCompletedValue").GetDecimal());
            Assert.Equal(250m, summary.GetProperty("estimatedScheduledValue").GetDecimal());
            Assert.Equal(50m, summary.GetProperty("completionRate").GetDecimal());
            var daily = result.GetProperty("dailyTrend").EnumerateArray().Single();
            Assert.Equal("2040-01-18", daily.GetProperty("date").GetString());
            Assert.Equal(2, daily.GetProperty("count").GetInt32());
            Assert.Equal(2, result.GetProperty("popularServices").EnumerateArray().Single().GetProperty("appointmentCount").GetInt32());
            Assert.Equal(2, result.GetProperty("dentistWorkload").EnumerateArray().Single().GetProperty("appointmentCount").GetInt32());
        }
        finally
        {
            await fixture.Db(db => db.Appointments.Where(a => a.DoctorId == data.Dentist.Id).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task ReportingIndex_IsCreatedByMigration()
    {
        var found = await fixture.Db(db => db.Database.SqlQueryRaw<int>(
            "SELECT count(*)::int AS \"Value\" FROM pg_indexes WHERE schemaname = 'public' AND indexname = 'IX_Appointments_AppointmentDate'").SingleAsync());
        Assert.Equal(1, found);
    }

    [Fact]
    public async Task HealthEndpoints_ReturnHealthyWithoutAuthentication()
    {
        using var client = fixture.Client();
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
            Assert.True(response.Headers.CacheControl?.NoStore == true);
        }
    }

    [Fact]
    public async Task HealthEndpoints_DatabaseUnavailableOnlyFailsReadiness()
    {
        // Override only this derived host with an unreachable loopback test database.
        // Never stop the shared test container or contact a remote database.
        using var app = fixture.App.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ApplicationDbContext>();
            services.AddScoped(_ => new ApplicationDbContext(
                new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseNpgsql("Host=127.0.0.1;Port=1;Database=brightsmile_test;Username=test_runner;Password=unused;Timeout=1;Command Timeout=1;Pooling=false")
                    .Options));
        }));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task HealthProbe_AcceptsInternalHttpWithoutRedirect()
    {
        using var client = fixture.App.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false
        });
        using var response = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task AssertError(HttpResponseMessage response, string code)
    {
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)response.StatusCode, payload.GetProperty("status").GetInt32());
        Assert.Equal(code, payload.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("traceId").GetString()));
    }

}

[ApiController]
[Route("api/test-failure")]
public sealed class TestFailureController : ControllerBase
{
    internal const string InternalMarker = "test-internal-exception-detail";

    [HttpGet]
    public IActionResult Fail() => throw new InvalidOperationException(InternalMarker);
}
