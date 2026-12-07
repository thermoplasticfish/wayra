namespace Wayra.API.Security;

/// <summary>
/// Simple sliding-window login rate limiter: max 5 attempts per minute per IP + normalized email.
/// </summary>
public sealed class LoginRateLimiter
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);

    public bool IsRateLimited(string clientIp, string normalizedEmail)
    {
        var now = DateTimeOffset.UtcNow;
        var key = $"{clientIp}|{normalizedEmail}";

        lock (_gate)
        {
            if (!_attempts.TryGetValue(key, out var timestamps))
            {
                timestamps = [];
                _attempts[key] = timestamps;
            }

            timestamps.RemoveAll(t => now - t > Window);
            timestamps.Add(now);
            return timestamps.Count > MaxAttempts;
        }
    }
}
