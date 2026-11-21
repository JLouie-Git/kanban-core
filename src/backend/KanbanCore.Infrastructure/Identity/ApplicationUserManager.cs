using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Application.Common.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Data.Common;

namespace KanbanCore.Infrastructure.Identity;

public sealed class ApplicationUserManager
    : UserManager<ApplicationUser>
{
    // Bound database work during sustained contention, including non-HTTP callers.
    private const int MaximumFailedAttemptSaveAttempts = 5;
    private static readonly TimeSpan FailedAttemptSaveTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockoutConfirmationTimeout = TimeSpan.FromSeconds(10);
    private CancellationToken? _failedAttemptSaveToken;

    private readonly AppDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ISecurityEventWriter _securityEvents;

    public ApplicationUserManager(
        IUserStore<ApplicationUser> store,
        IOptions<IdentityOptions> options,
        IPasswordHasher<ApplicationUser> passwordHasher,
        IEnumerable<IUserValidator<ApplicationUser>> userValidators,
        IEnumerable<IPasswordValidator<ApplicationUser>> passwordValidators,
        ILookupNormalizer normalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<ApplicationUser>> logger,
        AppDbContext context,
        IHttpContextAccessor httpContextAccessor,
        ISecurityEventWriter securityEvents)
        : base(store, options, passwordHasher, userValidators,
        passwordValidators, normalizer, errors, services, logger)
    {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
        _securityEvents = securityEvents;
    }

    protected override CancellationToken CancellationToken =>
        _failedAttemptSaveToken ?? _httpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;

    public override async Task<IdentityResult> AccessFailedAsync(ApplicationUser user)
    {
        // Once a wrong password has been checked, disconnecting must not cancel
        // its security-critical write. Bound the entire operation, including retries.
        using var timeout = new CancellationTokenSource(FailedAttemptSaveTimeout);
        _failedAttemptSaveToken = timeout.Token;
        try {
            return await SaveFailedAttemptAsync(user);
        } catch (OperationCanceledException) {
            // A timed-out write may have committed. Never replay its local changes.
            _context.Entry(user).State = EntityState.Detached;
            throw;
        } finally {
            _failedAttemptSaveToken = null;
        }
    }

    private async Task<IdentityResult> SaveFailedAttemptAsync(ApplicationUser user)
    {
        var securityStamp = user.SecurityStamp;
        var concurrencyErrorCode = ErrorDescriber.ConcurrencyFailure().Code;
        var writeStrategy = new FailedLoginWriteExecutionStrategy(_context);

        for (var attempt = 1; attempt <= MaximumFailedAttemptSaveAttempts; attempt++) {
            CancellationToken.ThrowIfCancellationRequested();

            IdentityResult result;

            // Identity increments the count for this failure next, so check one below the threshold.
            var reachesLockoutThreshold = user.AccessFailedCount >= Options.Lockout.MaxFailedAccessAttempts - 1;
            var previousConcurrencyStamp = user.ConcurrencyStamp;

            try {
                // This outer strategy also prevents nested SaveChanges retries.
                // A lost acknowledgement must remain an uncertain database failure,
                // not become a concurrency failure when EF replays the UPDATE.
                result = await writeStrategy.ExecuteAsync(() => base.AccessFailedAsync(user));

                // Identity resets the failed count when this attempt creates a lockout.
                // Its persisted expiry may already have elapsed when the save returns.
                if (result.Succeeded && reachesLockoutThreshold &&
                    user.AccessFailedCount == 0 && user.LockoutEnd is not null)
                {
                    _securityEvents.Write(new(SecurityAction.AccountLockedOut, SecurityOutcome.Succeeded,
                        user.Id, FailedAttemptCount: Options.Lockout.MaxFailedAccessAttempts,
                        LockoutEnd: user.LockoutEnd));
                }
            } catch (OperationCanceledException) {
                // The lockout may have saved before the timeout.
                // Match this update's stamp before logging it.
                // Use a new token with its own timeout because the original token is cancelled.
                _context.Entry(user).State = EntityState.Detached;
                if (HasAttemptedLockoutUpdate(user, reachesLockoutThreshold, previousConcurrencyStamp)) {
                    using var confirmationTimeout = new CancellationTokenSource(LockoutConfirmationTimeout);
                    await RecordConfirmedLockoutAsync(user, writeStrategy, confirmationTimeout.Token);
                }
                throw;
            } catch (Exception exception) when (
                exception is DbException { IsTransient: true } ||
                exception is DbUpdateException { InnerException: DbException { IsTransient: true } })
            {
                // The write may already be committed. Do not increment again or
                // leave uncertain local changes available for a later SaveChanges.
                _context.Entry(user).State = EntityState.Detached;
                if (HasAttemptedLockoutUpdate(user, reachesLockoutThreshold, previousConcurrencyStamp))
                    await RecordConfirmedLockoutAsync(user, writeStrategy, CancellationToken);
                Logger.LogWarning(exception,
                    "Failed-login write had an uncertain outcome; it will not be replayed.");
                return IdentityResult.Failed(ErrorDescriber.DefaultError());
            }

            if (result.Succeeded || !result.Errors.Any() ||
                !result.Errors.All(error => error.Code == concurrencyErrorCode))
                return result;

            // With database replay disabled, a concurrency failure means this UPDATE did not save.
            // Discard its local count/expiry/level before retrying against current state.
            // Do not retry ambiguous database/network failures here.
            await _context.Entry(user).ReloadAsync(CancellationToken);
            if (_context.Entry(user).State == EntityState.Detached ||
                !user.IsActive || !user.LockoutEnabled ||
                !string.Equals(user.SecurityStamp, securityStamp, StringComparison.Ordinal))
                return result;

            // Another attempt already locked the account. Never extend that lockout.
            if (await IsLockedOutAsync(user))
                return IdentityResult.Success;
        }

        Logger.LogWarning(
            "Could not record a failed login after {AttemptCount} concurrent update conflicts.",
            MaximumFailedAttemptSaveAttempts);
        return IdentityResult.Failed(ErrorDescriber.ConcurrencyFailure());
    }

    private async Task RecordConfirmedLockoutAsync(
        ApplicationUser attemptedUser,
        IExecutionStrategy strategy,
        CancellationToken confirmationToken)
    {
        try {
            // Identity assigns a new concurrency stamp before the UPDATE.
            // Matching it confirms this attempt persisted, rather than a different request's lockout.
            var persistedLockoutEnd = await strategy.ExecuteAsync(() => _context.Users
                .AsNoTracking()
                .Where(user => user.Id == attemptedUser.Id &&
                    user.ConcurrencyStamp == attemptedUser.ConcurrencyStamp &&
                    user.AccessFailedCount == 0 && user.LockoutLevel == attemptedUser.LockoutLevel)
                .Select(user => user.LockoutEnd)
                .SingleOrDefaultAsync(confirmationToken));

            if (persistedLockoutEnd is not null)
                _securityEvents.Write(new(SecurityAction.AccountLockedOut, SecurityOutcome.Succeeded,
                    attemptedUser.Id, FailedAttemptCount: Options.Lockout.MaxFailedAccessAttempts,
                    LockoutEnd: persistedLockoutEnd));
        } catch (Exception exception)
            when (exception is DbException or DbUpdateException or OperationCanceledException)
        {
            // The check has a time limit and continues if the client disconnects.
            // If it fails, the write may still have saved: do not retry it or log a lockout.
        }
    }

    private static bool HasAttemptedLockoutUpdate(
        ApplicationUser user,
        bool reachesLockoutThreshold,
        string? previousConcurrencyStamp)
    {
        return reachesLockoutThreshold &&
            user.AccessFailedCount == 0 &&
            user.LockoutEnd is not null &&
            user.ConcurrencyStamp is not null &&
            user.ConcurrencyStamp != previousConcurrencyStamp;
    }

    private sealed class FailedLoginWriteExecutionStrategy
        : ExecutionStrategy
    {
        public FailedLoginWriteExecutionStrategy(AppDbContext context)
            : base(context, maxRetryCount: 0, maxRetryDelay: TimeSpan.Zero)
        {
        }

        protected override bool ShouldRetryOn(Exception exception) => false;
    }
}
