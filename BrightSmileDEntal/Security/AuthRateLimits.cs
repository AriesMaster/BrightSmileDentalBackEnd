using System.Threading.RateLimiting;

namespace BrightSmileDEntal.Security;

internal static class AuthRateLimits
{
    internal const string Login = "auth-login";
    internal const string Register = "auth-register";
    internal const string ForgotPassword = "auth-forgot-password";
    internal const string ResetPassword = "auth-reset-password";

    internal static RateLimitPartition<string> Partition(int permitLimit)
    {
        // Render ingress does not expose a verified trusted proxy chain for this deployment.
        // Deliberately use a single per-policy budget rather than treating proxy peers as clients
        // or allowing callers to choose partitions via forwarded headers.
        return RateLimitPartition.GetFixedWindowLimiter("shared-ingress", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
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
