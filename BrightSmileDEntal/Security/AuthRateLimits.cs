using System.Threading.RateLimiting;

namespace BrightSmileDEntal.Security;

internal static class AuthRateLimits
{
    internal const string Login = "auth-login";
    internal const string Register = "auth-register";
    internal const string ForgotPassword = "auth-forgot-password";
    internal const string ResetPassword = "auth-reset-password";

    internal static RateLimitPartition<string> Partition(HttpContext context, int permitLimit)
    {
        // Use the actual peer address, never an untrusted client-supplied forwarding header.
        // Behind a proxy, configure trusted forwarding at the host before enabling per-client limits.
        var peer = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(peer, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(5),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
}

internal static class DemoAccountProtection
{
    // These are the public demo identities listed by the frontend and development seeder.
    // They are reserved; public password recovery must not invalidate shared recruiter credentials.
    private static readonly HashSet<string> Emails = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin@brightsmile.com", "dentist@brightsmile.com", "patient@brightsmile.com"
    };

    internal static bool IsReserved(string email) => Emails.Contains(email.Trim());
}
