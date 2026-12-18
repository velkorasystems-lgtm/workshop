using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record SignInResult(bool Ok, string? Token, string? Error, User? User);

/// <summary>
/// Passwords use ASP.NET Core's PasswordHasher (PBKDF2, HMAC-SHA512, 100,000 iterations, constant time compare).
/// Sessions live in the garage database so they can be ended at any time.
/// </summary>
public sealed class AuthService(WorkshopDb db, IClock clock)
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(12);
    public static readonly TimeSpan MaxSession = TimeSpan.FromDays(7);
    public const int FreeAttempts = 5;
    private static readonly PasswordHasher<User> Hasher = new();
    // Used when the username does not exist, so a wrong username takes as long as a wrong password.
    private static readonly string DummyHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

    public static string HashPassword(string password)
    {
        ValidatePassword(password);
        return Hasher.HashPassword(new User(), password);
    }

    public const int MinPasswordLength = 10;

    /// <summary>Passwords people pick first. Checked without case, after taking off digits and symbols at the end.</summary>
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "passw0rd", "qwerty", "qwertyuiop", "asdfgh", "asdfghjkl", "zxcvbnm", "letmein", "welcome", "admin",
        "administrator", "iloveyou", "monkey", "dragon", "football", "cricket", "sunshine", "princess", "abcdef", "abcdefgh",
        "abcdefghij", "abc", "changeme", "secret", "master", "owner", "garage", "workshop", "srilanka", "colombo", "lanka",
        "greenauto", "velkora", "toyota", "honda", "suzuki", "nissan", "user", "login", "test",
    };

    public static void ValidatePassword(string password)
    {
        if (password.Length < MinPasswordLength) throw new BusinessRuleException("password", $"Password must be at least {MinPasswordLength} characters.");
        if (password.Length > 128) throw new BusinessRuleException("password", "Password is too long.");
        var core = password.TrimEnd("0123456789!@#$%^&*()_+-=.?".ToCharArray());
        // Only digits (a phone number, a date, 1234567890) is the first thing tried.
        if (password.Distinct().Count() <= 2 || password.All(char.IsDigit) || IsRun(password) || Common.Contains(core) || Common.Contains(password))
            throw new BusinessRuleException("password", "That password is too easy to guess. Use three or four unrelated words, or a mix of letters and numbers.");
    }

    /// <summary>1234567890, abcdefghij, 9876543210 and the like.</summary>
    private static bool IsRun(string p)
    {
        if (p.Length < 2) return false;
        var step = p[1] - p[0];
        if (step is not (1 or -1)) return false;
        for (var i = 2; i < p.Length; i++) if (p[i] - p[i - 1] != step) return false;
        return true;
    }

    public async Task<SignInResult> SignInAsync(string? username, string? password, string ip, string userAgent, CancellationToken ct = default)
    {
        var name = Text.Clean(username).ToLowerInvariant();
        var pass = password ?? "";
        var user = name.Length == 0 ? null : await db.Users.FirstOrDefaultAsync(u => u.Username == name, ct);
        // One answer for every failure, so the sign in page doesn't tell a stranger which usernames exist or are resting.
        const string generic = "Username or password is not correct. After several wrong tries a login rests for a few minutes.";

        if (user is null)
        {
            Hasher.VerifyHashedPassword(new User(), DummyHash, pass);
            return new(false, null, generic, null);
        }
        if (user.DeletedAt is not null) { Hasher.VerifyHashedPassword(new User(), DummyHash, pass); return new(false, null, generic, null); }
        // A resting login is not checked at all, so guessing can't go on while it rests.
        if (user.LockedUntil is { } until && until > clock.Now)
        {
            Hasher.VerifyHashedPassword(new User(), DummyHash, pass);
            return new(false, null, generic, null);
        }

        var check = Hasher.VerifyHashedPassword(user, user.PasswordHash, pass);
        if (check == PasswordVerificationResult.Failed)
        {
            // Counted, and the rest worked out, in one statement in the database, so wrong tries sent at the same moment all
            // count and the longest rest wins. 1, 2, 4, 8 ... minutes after the fifth, at most one hour.
            var now = clock.Now.ToUniversalTime();
            await db.Database.SqlQuery<int>($"""
                UPDATE users SET failed_sign_ins = failed_sign_ins + 1,
                    locked_until = CASE WHEN failed_sign_ins + 1 >= {FreeAttempts}
                        THEN {now} + make_interval(mins => LEAST(60, power(2, failed_sign_ins + 1 - {FreeAttempts}))::int)
                        ELSE locked_until END
                WHERE id = {user.Id} RETURNING failed_sign_ins AS "Value"
                """).ToListAsync(ct);
            await db.Entry(user).ReloadAsync(ct);
            Audit.Add(db, clock, null, "sign_in_failed", "user", user.Id);
            await db.SaveChangesAsync(ct);
            return new(false, null, generic, null);
        }
        // Only someone who knows the password learns that the login is switched off.
        if (!user.IsActive) return new(false, null, "This login is switched off. Ask the owner.", null);
        if (check == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = Hasher.HashPassword(user, pass);
        if (user.Role == Role.Technician && (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.TechnicianLogins == false)
            return new(false, null, "Technicians don't sign in at this garage. The workshop manager keeps the work order.", null);

        user.FailedSignIns = 0;
        user.LockedUntil = null;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.Sessions.Add(new Session
        {
            TokenHash = HashToken(token),
            UserId = user.Id,
            CreatedAt = clock.Now,
            LastSeenAt = clock.Now,
            ExpiresAt = clock.Now.Add(MaxSession),
            IpAddress = Text.Clean(ip),
            UserAgent = Text.Clean(userAgent).Length > 300 ? Text.Clean(userAgent)[..300] : Text.Clean(userAgent),
        });
        Audit.Add(db, clock, Permissions.ActorFor(user), "sign_in", "user", user.Id);
        await db.SaveChangesAsync(ct);
        return new(true, token, null, user);
    }

    /// <summary>A person changes his own password. Needs the current one. His other sessions are signed out.</summary>
    public async Task ChangeOwnPasswordAsync(Actor actor, string? current, string? next, string? keepToken, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == actor.UserId, ct) ?? throw new NotFoundException("User not found.");
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, current ?? "") == PasswordVerificationResult.Failed)
            throw new BusinessRuleException("current", "Current password is not correct.");
        if ((next ?? "") == (current ?? "")) throw new BusinessRuleException("password", "Choose a password different from the current one.");
        user.PasswordHash = HashPassword(next ?? "");
        var keep = string.IsNullOrEmpty(keepToken) ? null : HashToken(keepToken);
        var others = await db.Sessions.Where(x => x.UserId == user.Id && x.RevokedAt == null).ToListAsync(ct);
        foreach (var x in others.Where(x => keep is null || !x.TokenHash.SequenceEqual(keep))) x.RevokedAt = clock.Now;
        Audit.Add(db, clock, actor, "change_own_password", "user", user.Id);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Returns the user for a session token, or null if the session is missing, ended or idle too long.</summary>
    public async Task<User?> ValidateAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = HashToken(token);
        var s = await db.Sessions.Include(x => x.User).FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        var now = clock.Now;
        if (s?.User is null || s.RevokedAt is not null || s.ExpiresAt <= now || s.LastSeenAt.Add(IdleTimeout) <= now || !s.User.IsActive || s.User.DeletedAt is not null)
            return null;
        if (now - s.LastSeenAt > TimeSpan.FromMinutes(5))
        {
            s.LastSeenAt = now;
            await db.SaveChangesAsync(ct);
        }
        return s.User;
    }

    public async Task SignOutAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token)) return;
        var hash = HashToken(token);
        var s = await db.Sessions.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (s is null || s.RevokedAt is not null) return;
        s.RevokedAt = clock.Now;
        await db.SaveChangesAsync(ct);
    }

    public static byte[] HashToken(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
}
