using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.Infrastructure.Services;

public sealed class RegistrationService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    IAuthService auth,
    IAuthTransaction authTransaction,
    IEmailSender emailSender,
    IOptions<RegistrationOptions> options,
    TimeProvider clock,
    ILogger<RegistrationService> logger) : IRegistrationService
{
    private const string InvalidSessionMessage = "Invalid or expired registration. Please start again.";
    private readonly RegistrationOptions _options = options.Value;

    public async Task<RegistrationStartResult> StartAsync(string email, CancellationToken ct = default)
    {
        var normalizedEmail = users.NormalizeEmail(email)!;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var registration = new PendingRegistration {
            Id = Guid.NewGuid(), Email = email, NormalizedEmail = normalizedEmail,
            SessionHash = HashSecret(secret)
        };
        var otp = NewOtp();
        IssueOtp(registration, secret, otp, clock.GetUtcNow());
        var deliveryAttempted = false;

        try {
            await InTransactionAsync(async () => {
                // Exact capacity checks use one transaction-bound creation lock, then the email lock.
                await LockAsync("registration-capacity", ct);
                await LockAsync(normalizedEmail, ct);
                // Recover a committed send without resending after a lost commit acknowledgement.
                if (deliveryAttempted) {
                    if (await db.PendingRegistrations.AnyAsync(x => x.Id == registration.Id && x.SessionHash == registration.SessionHash, ct))
                        return true;
                    throw new DeliveryException();
                }
                var now = clock.GetUtcNow();
                if (await db.Users.AnyAsync(x => x.NormalizedEmail == normalizedEmail, ct) ||
                    await db.PendingRegistrations.CountAsync(x => x.NormalizedEmail == normalizedEmail && x.ExpiresAt > now, ct) >= _options.MaxPendingPerEmail ||
                    await db.PendingRegistrations.CountAsync(x => x.ExpiresAt > now, ct) >= _options.MaxPendingRegistrations ||
                    !await ReserveDeliveryAsync(normalizedEmail, now, ct))
                    return false;

                IssueOtp(registration, secret, otp, now);
                db.PendingRegistrations.Add(registration);
                await db.SaveChangesAsync(ct);
                deliveryAttempted = true;
                await SendOtpAsync(email, otp, ct);
                return true;
            }, ct);
        } catch (DeliveryException) {
            logger.LogWarning("Registration email delivery could not be completed.");
        }

        // Use the same public shape and deadline durations for ineligible and failed requests.
        return new RegistrationStartResult(Status(registration), secret);
    }

    public async Task<bool> VerifyAsync(Guid registrationId, string secret, string otp, CancellationToken ct = default)
    {
        return await WithSessionAsync(registrationId, secret, async registration => {
            var now = clock.GetUtcNow();
            if (registration.OtpHash is null || registration.OtpExpiresAt <= now)
                return false;

            if (!Matches(registration.OtpHash, HashOtp(secret, otp))) {
                registration.FailedAttempts++;
                if (registration.FailedAttempts >= _options.MaxOtpAttempts)
                    db.PendingRegistrations.Remove(registration);
                return false;
            }

            registration.OtpHash = null;
            registration.ExpiresAt = now.AddMinutes(_options.SessionLifetimeMinutes);
            return true;
        }, false, ct);
    }

    public async Task<RegistrationStatus?> ResendAsync(Guid registrationId, string secret, CancellationToken ct = default)
    {
        var deliveryAttempted = false;
        string? issuedHash = null;
        try {
            return await WithSessionAsync<RegistrationStatus?>(registrationId, secret, async registration => {
                if (deliveryAttempted) {
                    if (registration.OtpHash == issuedHash)
                        return Status(registration);
                    throw new DeliveryException();
                }
                var now = clock.GetUtcNow();
                if (registration.OtpHash is null || registration.OtpExpiresAt > now ||
                    registration.Resends >= _options.MaxOtpResends ||
                    !await ReserveDeliveryAsync(registration.NormalizedEmail, now, ct))
                    return null;

                registration.Resends++;
                var otp = NewOtp();
                while (Matches(registration.OtpHash, HashOtp(secret, otp)))
                    otp = NewOtp();
                IssueOtp(registration, secret, otp, now);
                await db.SaveChangesAsync(ct);
                deliveryAttempted = true;
                issuedHash = registration.OtpHash;
                await SendOtpAsync(registration.Email, otp, ct);
                return Status(registration);
            }, null, ct);
        } catch (DeliveryException) {
            logger.LogWarning("Registration email delivery could not be completed.");
            return null;
        }
    }

    public async Task CompleteAsync(Guid registrationId, string secret, CompleteRegistrationRequest request, CancellationToken ct = default)
    {
        string? createdUserId = null;

        // Account creation and deletion of every attempt for this email share the Identity transaction.
        async Task<bool> CreateAccountAsync(CancellationToken transactionCt)
        {
            var registration = await ReadSessionAsync(registrationId, secret, transactionCt);
            if (registration is null || registration.OtpHash is not null)
                throw new InvalidInputException(InvalidSessionMessage);

            createdUserId = await auth.CreateUserWithDefaultRoleAsync(
                new RegisterRequest(registration.Email, request.Username, request.Password));
            await db.PendingRegistrations.Where(x => x.NormalizedEmail == registration.NormalizedEmail)
                .ExecuteDeleteAsync(transactionCt);
            return true;
        }

        // A lost commit acknowledgement is successful only for this account and consumed session.
        async Task<bool> VerifyAccountCommittedAsync(CancellationToken verificationCt)
        {
            return createdUserId is not null &&
                await db.Users.AnyAsync(x => x.Id == createdUserId && x.EmailConfirmed, verificationCt) &&
                !await db.PendingRegistrations.AnyAsync(x => x.Id == registrationId, verificationCt);
        }

        try {
            await authTransaction.ExecuteAsync(
                operation: CreateAccountAsync,
                verifySucceeded: VerifyAccountCommittedAsync,
                ct: ct);
        } catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            throw new IdentityConflictException("Unable to complete registration.");
        }
    }

    public async Task<int> CleanupAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var deleted = await db.PendingRegistrations.Where(x => x.ExpiresAt <= now || x.FailedAttempts >= _options.MaxOtpAttempts)
            .ExecuteDeleteAsync(ct);
        var throttleRetention = TimeSpan.FromHours(1);
        var cooldown = TimeSpan.FromSeconds(_options.EmailCooldownSeconds);
        if (cooldown > throttleRetention)
            throttleRetention = cooldown;
        var throttleCutoff = now - throttleRetention;
        await db.RegistrationEmailThrottles.Where(x => x.LastSentAt <= throttleCutoff)
            .ExecuteDeleteAsync(ct);
        return deleted;
    }

    private async Task<T> WithSessionAsync<T>(Guid id, string secret, Func<PendingRegistration, Task<T>> operation, T invalid, CancellationToken ct)
    {
        return await InTransactionAsync(async () => {
            var registration = await ReadSessionAsync(id, secret, ct);
            if (registration is null)
                return invalid;
            var result = await operation(registration);
            await db.SaveChangesAsync(ct);
            return result;
        }, ct);
    }

    private async Task<PendingRegistration?> ReadSessionAsync(Guid id, string secret, CancellationToken ct)
    {
        if (secret.Length != 64)
            return null;

        // Discover only the lock key, then read fresh state after acquiring the email lock.
        var email = await db.PendingRegistrations.Where(x => x.Id == id)
            .Select(x => x.NormalizedEmail).SingleOrDefaultAsync(ct);
        if (email is null)
            return null;
        await LockAsync(email, ct);
        var registration = await db.PendingRegistrations.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (registration is null || !Matches(registration.SessionHash, HashSecret(secret)))
            return null;
        if (registration.ExpiresAt <= clock.GetUtcNow() || registration.FailedAttempts >= _options.MaxOtpAttempts)
            return null;
        return registration;
    }

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async transactionCt => {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(transactionCt);
            var result = await operation();
            await transaction.CommitAsync(transactionCt);
            return result;
        }, ct);
    }

    private async Task LockAsync(string key, CancellationToken ct)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("kanbancore-registration:" + key));
        var lockId = BinaryPrimitives.ReadInt64BigEndian(hash);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
    }

    private async Task<bool> ReserveDeliveryAsync(string email, DateTimeOffset now, CancellationToken ct)
    {
        var throttle = await db.RegistrationEmailThrottles.SingleOrDefaultAsync(x => x.NormalizedEmail == email, ct);
        if (throttle is null) {
            throttle = new RegistrationEmailThrottle { NormalizedEmail = email, WindowStartedAt = now };
            db.RegistrationEmailThrottles.Add(throttle);
        } else {
            if (throttle.LastSentAt.AddSeconds(_options.EmailCooldownSeconds) > now)
                return false;
            if (throttle.WindowStartedAt.AddHours(1) <= now) {
                throttle.WindowStartedAt = now;
                throttle.SentCount = 0;
            }
            if (throttle.SentCount >= _options.MaxEmailsPerHour)
                return false;
        }
        throttle.LastSentAt = now;
        throttle.SentCount++;
        return true;
    }

    private void IssueOtp(PendingRegistration registration, string secret, string otp, DateTimeOffset now)
    {
        registration.OtpHash = HashOtp(secret, otp);
        registration.OtpExpiresAt = now.AddMinutes(_options.OtpLifetimeMinutes);
        // Keep expired codes eligible for remaining resends, then delete after the final code expires.
        registration.ExpiresAt = registration.OtpExpiresAt.AddMinutes(
            (_options.MaxOtpResends - registration.Resends) * _options.OtpLifetimeMinutes);
    }

    private async Task SendOtpAsync(string email, string otp, CancellationToken ct)
    {
        try {
            await emailSender.SendAsync(new EmailMessage(email, "Your KanbanCore registration code",
                $"Your verification code is {otp}. It expires in {_options.OtpLifetimeMinutes} minutes.\n\nIf you did not request this, ignore this email."), ct);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            // Provider exceptions can contain credentials or the full email body. Never retain them.
            throw new DeliveryException();
        }
    }

    private static RegistrationStatus Status(PendingRegistration registration) =>
        new(registration.Id, registration.OtpExpiresAt, registration.ExpiresAt);
    private static string NewOtp() => RandomNumberGenerator.GetInt32(1000000).ToString("D6", CultureInfo.InvariantCulture);
    private static string HashSecret(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    // The cookie secret is a high-entropy HMAC key; a database dump cannot brute-force six-digit codes.
    private static string HashOtp(string secret, string otp) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(otp)));
    private static bool Matches(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    private sealed class DeliveryException : Exception;
}
