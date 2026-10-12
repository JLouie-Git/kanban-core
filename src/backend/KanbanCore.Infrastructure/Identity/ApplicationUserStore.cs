using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure.Identity;

public sealed class ApplicationUserStore(
    AppDbContext context,
    IOptions<AccountLockoutOptions> lockoutOptions,
    IOptions<IdentityOptions> identityOptions)
    : UserStore<ApplicationUser, IdentityRole, AppDbContext, string>(context)
{
    // At this level, even a one-tick initial duration exceeds every positive
    // TimeSpan duration. Further escalation cannot change the capped duration.
    // This calculation limit is separate from the configured MaximumDuration.
    private const int MaximumLockoutLevel = 63;

    public override Task SetLockoutEndDateAsync(
        ApplicationUser user,
        DateTimeOffset? lockoutEnd,
        CancellationToken cancellationToken = default)
    {
        // Identity calls this before resetting the threshold count and saving the user.
        // Persist escalation and the Identity lockout together in that same concurrency-checked update.
        if (lockoutEnd > DateTimeOffset.UtcNow &&
            user.AccessFailedCount >= identityOptions.Value.Lockout.MaxFailedAccessAttempts)
        {
            var options = lockoutOptions.Value;
            var escalatedDurationTicks = (double)options.InitialDuration.Ticks *
                Math.Pow(2, Math.Min(user.LockoutLevel, MaximumLockoutLevel));
            var lockoutDuration = TimeSpan.FromTicks((long)Math.Min(escalatedDurationTicks, options.MaximumDuration.Ticks));
            lockoutEnd = DateTimeOffset.UtcNow.Add(lockoutDuration);
            user.LockoutLevel = Math.Min(user.LockoutLevel, MaximumLockoutLevel - 1) + 1;
        }

        return base.SetLockoutEndDateAsync(user, lockoutEnd, cancellationToken);
    }
}
