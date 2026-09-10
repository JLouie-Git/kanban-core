using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Identity;

public sealed class ApplicationUserManager(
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
    IHttpContextAccessor httpContextAccessor)
    : UserManager<ApplicationUser>(store, options, passwordHasher, userValidators,
        passwordValidators, normalizer, errors, services, logger)
{
    // Bound database work during sustained contention, including non-HTTP callers.
    private const int MaximumFailedAttemptSaveAttempts = 5;

    protected override CancellationToken CancellationToken =>
        httpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;

    public override async Task<IdentityResult> AccessFailedAsync(ApplicationUser user)
    {
        var securityStamp = user.SecurityStamp;
        var concurrencyErrorCode = ErrorDescriber.ConcurrencyFailure().Code;

        for (var attempt = 1; attempt <= MaximumFailedAttemptSaveAttempts; attempt++)
        {
            CancellationToken.ThrowIfCancellationRequested();
            var result = await base.AccessFailedAsync(user);
            if (result.Succeeded || !result.Errors.Any() ||
                !result.Errors.All(error => error.Code == concurrencyErrorCode))
                return result;

            // A concurrency failure confirms this attempt was not saved. 
            // Discard its local count/expiry/level before retrying against current state.
            // Do not retry ambiguous database/network failures here.
            await context.Entry(user).ReloadAsync(CancellationToken);
            if (context.Entry(user).State == EntityState.Detached ||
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
}
