using KanbanCore.Domain.Enums;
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

public sealed class RegistrationService : IRegistrationService
{
    private const string InvalidSessionMessage = "Invalid or expired registration. Please start again.";
    private readonly RegistrationOptions _options;

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IAuthService _auth;
    private readonly IAuthTransaction _authTransaction;
    private readonly RegistrationQueue _queue;
    private readonly IEmailSender _emailSender;
    private readonly TimeProvider _clock;
    private readonly ILogger<RegistrationService> _logger;

    public RegistrationService(
        AppDbContext db,
        UserManager<ApplicationUser> users,
        IAuthService auth,
        IAuthTransaction authTransaction,
        RegistrationQueue queue,
        IEmailSender emailSender,
        IOptions<RegistrationOptions> options,
        TimeProvider clock,
        ILogger<RegistrationService> logger)
    {
        _db = db;
        _users = users;
        _auth = auth;
        _authTransaction = authTransaction;
        _queue = queue;
        _emailSender = emailSender;
        _clock = clock;
        _logger = logger;
        _options = options.Value;
    }

    public Task<RegistrationStartResult> StartAsync(string email, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var normalizedEmail = _users.NormalizeEmail(email)!;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var registration = new PendingRegistration {
            Id = Guid.NewGuid(), Email = email, NormalizedEmail = normalizedEmail,
            SessionHash = HashSecret(secret)
        };
        var otp = NewOtp();
        IssueOtp(registration, secret, otp, _clock.GetUtcNow());
        if (!_queue.TryEnqueue(new RegistrationStartDeliveryRequest(registration, otp)))
            _logger.LogWarning("Registration queue is full; request was not queued.");

        // Queue every address before account lookup so SMTP cannot reveal account eligibility.
        return Task.FromResult(new RegistrationStartResult(Status(registration), secret));
    }

    public async Task DeliverAsync(RegistrationDeliveryRequest request, CancellationToken ct = default)
    {
        switch (request) {
            case RegistrationStartDeliveryRequest start:
                await DeliverStartAsync(start, ct);
                break;
            case RegistrationResendDeliveryRequest resend:
                if (resend.RequestedAt.AddMinutes(_options.OtpLifetimeMinutes) <= _clock.GetUtcNow())
                    return;
                try {
                    await DeliverResendAsync(resend.RegistrationId, resend.SessionSecret, ct, resend.RequestedAt);
                } catch (InvalidInputException) {
                    // Rejected delivery requests must not change the eligibility-neutral public response.
                }
                break;
        }
    }

    public Task<RegistrationStatus> ResendAsync(Guid registrationId, string secret, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.GetUtcNow();
        if (!_queue.TryEnqueue(new RegistrationResendDeliveryRequest(registrationId, secret, now)))
            _logger.LogWarning("Registration queue is full; request was not queued.");

        // These public retry deadlines never depend on account eligibility or pending database state.
        var otpExpiresAt = now.AddMinutes(_options.OtpLifetimeMinutes);
        var expiresAt = otpExpiresAt.AddMinutes(_options.MaxOtpResends * _options.OtpLifetimeMinutes);
        return Task.FromResult(new RegistrationStatus(registrationId, otpExpiresAt, expiresAt));
    }

    public async Task DeliverStartAsync(RegistrationStartDeliveryRequest request, CancellationToken ct)
    {
        var registration = request.Registration;
        var normalizedEmail = registration.NormalizedEmail;
        var deliveryAttempted = false;

        try {
            await InTransactionAsync(async () => {
                // Exact capacity checks use one transaction-bound creation lock, then the email lock.
                await LockAsync("registration-capacity", ct);
                await LockAsync(normalizedEmail, ct);
                // Recover a committed send without resending after a lost commit acknowledgement.
                if (deliveryAttempted) {
                    if (await _db.PendingRegistrations.AnyAsync(x => x.Id == registration.Id && x.SessionHash == registration.SessionHash, ct))
                        return true;
                    throw new DeliveryException();
                }
                var now = _clock.GetUtcNow();
                if (registration.OtpExpiresAt <= now ||
                    await _db.Users.AnyAsync(x => x.NormalizedEmail == normalizedEmail, ct) ||
                    await _db.PendingRegistrations.CountAsync(x => x.NormalizedEmail == normalizedEmail && x.ExpiresAt > now, ct) >= _options.MaxPendingPerEmail ||
                    await _db.PendingRegistrations.CountAsync(x => x.ExpiresAt > now, ct) >= _options.MaxPendingRegistrations ||
                    !await ReserveDeliveryAsync(normalizedEmail, now, ct))
                    return false;

                _db.PendingRegistrations.Add(registration);
                await _db.SaveChangesAsync(ct);
                deliveryAttempted = true;
                await SendOtpAsync(registration.Email, request.Otp, ct);
                return true;
            }, ct);
        } catch (DeliveryException) {
            _logger.LogWarning("Registration email delivery could not be completed.");
        }
    }

    public async Task<bool> VerifyAsync(Guid registrationId, string secret, string otp, CancellationToken ct = default)
    {
        var verificationRequestId = Guid.NewGuid();
        var mutationSaved = false;
        var registrationDeleted = false;
        var verificationSucceeded = false;

        // Persist exactly one verification result under the registration email lock.
        async Task<bool> VerifyCodeAsync(CancellationToken transactionCt)
        {
            mutationSaved = false;
            registrationDeleted = false;
            var registration = await ReadSessionAsync(registrationId, secret, transactionCt);
            var now = _clock.GetUtcNow();
            if (registration is null)
                return false;

            if (registration.VerificationRequestIds.Contains(verificationRequestId)) {
                mutationSaved = true;
                return verificationSucceeded;
            }
            if (registration.OtpHash is null || registration.OtpExpiresAt <= now)
                return false;

            verificationSucceeded = Matches(registration.OtpHash, HashOtp(secret, otp));
            if (!verificationSucceeded) {
                registration.FailedAttempts++;
                if (registration.FailedAttempts >= _options.MaxOtpAttempts) {
                    _db.PendingRegistrations.Remove(registration);
                    registrationDeleted = true;
                }
            } else {
                registration.OtpHash = null;
                registration.ExpiresAt = now.AddMinutes(_options.SessionLifetimeMinutes);
            }

            // Keep earlier request IDs when another verification changes the row; the attempt limit bounds this list.
            if (!registrationDeleted)
                registration.VerificationRequestIds = [.. registration.VerificationRequestIds, verificationRequestId];
            await _db.SaveChangesAsync(transactionCt);
            mutationSaved = true;
            return verificationSucceeded;
        }

        // Recover only the result written by this invocation after an uncertain commit.
        async Task<bool> VerifyResultCommittedAsync(CancellationToken verificationCt)
        {
            if (!mutationSaved)
                return false;
            if (registrationDeleted)
                return !await _db.PendingRegistrations.AnyAsync(registration => registration.Id == registrationId, verificationCt);

            return await _db.PendingRegistrations.AnyAsync(registration =>
                registration.Id == registrationId && registration.VerificationRequestIds.Contains(verificationRequestId),
                verificationCt);
        }

        return await _authTransaction.ExecuteAsync(
            operation: VerifyCodeAsync,
            verifySucceeded: VerifyResultCommittedAsync,
            ct: ct);
    }

    public async Task<RegistrationStatus?> DeliverResendAsync(Guid registrationId, string secret, CancellationToken ct = default,
        DateTimeOffset? requestedAt = null)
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
                var now = _clock.GetUtcNow();
                if (requestedAt is not null && requestedAt.Value.AddMinutes(_options.OtpLifetimeMinutes) <= now)
                    return null;
                if (registration.OtpHash is null)
                    throw new InvalidInputException("Your email is already verified. Complete your account details.");
                if (registration.OtpExpiresAt > now)
                    throw new InvalidInputException("Your current code hasn't expired yet. Wait for the resend countdown to finish.");
                if (registration.Resends >= _options.MaxOtpResends)
                    throw new InvalidInputException("You've used all resend attempts. Select Start again to request a new code.");
                if (!await ReserveDeliveryAsync(registration.NormalizedEmail, now, ct))
                    throw new InvalidInputException("Too many codes have been requested for this email. Please try again later.");

                registration.Resends++;
                var otp = NewOtp();
                while (Matches(registration.OtpHash, HashOtp(secret, otp)))
                    otp = NewOtp();
                IssueOtp(registration, secret, otp, requestedAt ?? now);
                await _db.SaveChangesAsync(ct);
                deliveryAttempted = true;
                issuedHash = registration.OtpHash;
                await SendOtpAsync(registration.Email, otp, ct);
                return Status(registration);
            }, null, ct);
        } catch (DeliveryException) {
            _logger.LogWarning("Registration email delivery could not be completed.");
            throw new InvalidInputException("We couldn't send a new code. Please try again shortly.");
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

            createdUserId = await _auth.CreateUserWithDefaultRoleAsync(
                new RegisterRequest(registration.Email, request.Username, request.Password));
            
            UserAccountActivity.Record(_db, ActivityEventType.UserAccountCreated, createdUserId, createdUserId);
            
            await _db.SaveChangesAsync(transactionCt);
            await _db.PendingRegistrations.Where(x => x.NormalizedEmail == registration.NormalizedEmail)
                .ExecuteDeleteAsync(transactionCt);
            return true;
        }

        // A lost commit acknowledgement is successful only for this account and consumed session.
        async Task<bool> VerifyAccountCommittedAsync(CancellationToken verificationCt)
        {
            return createdUserId is not null &&
                await _db.Users.AnyAsync(x => x.Id == createdUserId && x.EmailConfirmed, verificationCt) &&
                !await _db.PendingRegistrations.AnyAsync(x => x.Id == registrationId, verificationCt);
        }

        try {
            await _authTransaction.ExecuteAsync(
                operation: CreateAccountAsync,
                verifySucceeded: VerifyAccountCommittedAsync,
                ct: ct);
        } catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            throw new IdentityConflictException("Unable to complete registration.");
        }
    }

    public async Task<int> CleanupAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var expiredEmails = await _db.PendingRegistrations
            .Where(registration => registration.ExpiresAt <= now || registration.FailedAttempts >= _options.MaxOtpAttempts)
            .Select(registration => registration.NormalizedEmail)
            .Distinct()
            .ToListAsync(ct);
        var deleted = 0;
        foreach (var normalizedEmail in expiredEmails) {
            deleted += await InTransactionAsync(async () => {
                // Let active verification or resend finish, then recheck its possibly extended deadline.
                await LockAsync(normalizedEmail, ct);
                return await _db.PendingRegistrations
                    .Where(registration => registration.NormalizedEmail == normalizedEmail &&
                        (registration.ExpiresAt <= now || registration.FailedAttempts >= _options.MaxOtpAttempts))
                    .ExecuteDeleteAsync(ct);
            }, ct);
        }
        var throttleRetention = TimeSpan.FromHours(1);
        var cooldown = TimeSpan.FromSeconds(_options.EmailCooldownSeconds);
        if (cooldown > throttleRetention)
            throttleRetention = cooldown;
        var throttleCutoff = now - throttleRetention;
        var staleEmails = await _db.RegistrationEmailThrottles
            .Where(throttle => throttle.LastSentAt <= throttleCutoff)
            .Select(throttle => throttle.NormalizedEmail)
            .ToListAsync(ct);

        foreach (var normalizedEmail in staleEmails) {
            await InTransactionAsync(async () => {
                // Share the delivery lock and recheck freshness after waiting for an active registration.
                await LockAsync(normalizedEmail, ct);
                return await _db.RegistrationEmailThrottles
                    .Where(throttle => throttle.NormalizedEmail == normalizedEmail && throttle.LastSentAt <= throttleCutoff)
                    .ExecuteDeleteAsync(ct);
            }, ct);
        }

        return deleted;
    }

    private async Task<T> WithSessionAsync<T>(Guid id, string secret, Func<PendingRegistration, Task<T>> operation, T invalid, CancellationToken ct)
    {
        return await InTransactionAsync(async () => {
            var registration = await ReadSessionAsync(id, secret, ct);
            if (registration is null)
                return invalid;
            var result = await operation(registration);
            await _db.SaveChangesAsync(ct);
            return result;
        }, ct);
    }

    private async Task<PendingRegistration?> ReadSessionAsync(Guid id, string secret, CancellationToken ct)
    {
        if (secret.Length != 64)
            return null;

        // Discover only the lock key, then read fresh state after acquiring the email lock.
        var email = await _db.PendingRegistrations.Where(x => x.Id == id)
            .Select(x => x.NormalizedEmail).SingleOrDefaultAsync(ct);
        if (email is null)
            return null;
        await LockAsync(email, ct);
        var registration = await _db.PendingRegistrations.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (registration is null || !Matches(registration.SessionHash, HashSecret(secret)))
            return null;
        if (registration.ExpiresAt <= _clock.GetUtcNow() || registration.FailedAttempts >= _options.MaxOtpAttempts)
            return null;
        return registration;
    }

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        return await _db.Database.CreateExecutionStrategy().ExecuteAsync(async transactionCt => {
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(transactionCt);
            var result = await operation();
            await transaction.CommitAsync(transactionCt);
            return result;
        }, ct);
    }

    private Task LockAsync(string key, CancellationToken ct)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("kanbancore-registration:" + key));
        var lockId = BinaryPrimitives.ReadInt64BigEndian(hash);
        return _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
    }

    private async Task<bool> ReserveDeliveryAsync(string email, DateTimeOffset now, CancellationToken ct)
    {
        // Delivery and cleanup hold the same email lock until their transactions finish.
        var throttle = await _db.RegistrationEmailThrottles
            .SingleOrDefaultAsync(throttle => throttle.NormalizedEmail == email, ct);
        if (throttle is null) {
            _db.RegistrationEmailThrottles.Add(new RegistrationEmailThrottle {
                NormalizedEmail = email,
                WindowStartedAt = now,
                LastSentAt = now,
                SentCount = 1
            });
            return true;
        }

        if (throttle.LastSentAt > now.AddSeconds(-_options.EmailCooldownSeconds))
            return false;

        if (throttle.WindowStartedAt <= now.AddHours(-1)) {
            throttle.WindowStartedAt = now;
            throttle.SentCount = 0;
        }
        if (throttle.SentCount >= _options.MaxEmailsPerHour)
            return false;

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
            await _emailSender.SendAsync(new EmailMessage(email, "Your KanbanCore registration code",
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
