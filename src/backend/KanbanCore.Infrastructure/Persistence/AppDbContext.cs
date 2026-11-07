using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Persistence
{
    public class AppDbContext : IdentityDbContext<ApplicationUser>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<AccountActivity> AccountActivities => Set<AccountActivity>();

        public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
        public DbSet<PendingRegistration> PendingRegistrations => Set<PendingRegistration>();
        public DbSet<RegistrationEmailThrottle> RegistrationEmailThrottles => Set<RegistrationEmailThrottle>();

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnsureActivityHistoryIsImmutable();
            try {
                return base.SaveChanges(acceptAllChangesOnSuccess);
            } catch {
                DiscardPendingActivities();
                throw;
            }
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnsureActivityHistoryIsImmutable();
            try {
                return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            } catch {
                DiscardPendingActivities();
                throw;
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(AppDbContext).Assembly,
                t => t.Namespace == "KanbanCore.Infrastructure.Identity.Configurations");
        }

        private void EnsureActivityHistoryIsImmutable()
        {
            if (ChangeTracker.Entries<AccountActivity>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
                throw new InvalidOperationException("Activity history cannot be updated or individually deleted.");
        }

        private void DiscardPendingActivities()
        {
            foreach (var entry in ChangeTracker.Entries<AccountActivity>().Where(entry => entry.State == EntityState.Added).ToArray())
                entry.State = EntityState.Detached;
        }
    }
}
