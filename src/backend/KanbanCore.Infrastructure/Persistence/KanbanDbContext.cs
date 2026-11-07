using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KanbanCore.Infrastructure.Persistence
{
    public class KanbanDbContext : DbContext
    {
        public KanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

        // Only the unit of work registers ownership; repositories may participate but never finalize it.
        internal IDbContextTransaction? UnitOfWorkTransaction { get; set; }

        public DbSet<Project> Projects => Set<Project>();
        public DbSet<Activity> Activities => Set<Activity>();
        public DbSet<Board> Boards => Set<Board>();
        public DbSet<Column> Columns => Set<Column>();
        public DbSet<Status> Statuses => Set<Status>();
        public DbSet<TaskItem> TaskItems => Set<TaskItem>();
        public DbSet<TaskComment> TaskComments => Set<TaskComment>();
        public DbSet<TaskCommentRevision> TaskCommentRevisions => Set<TaskCommentRevision>();
        public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
        public DbSet<ProjectMembershipLimitGuard> ProjectMembershipLimitGuards => Set<ProjectMembershipLimitGuard>();

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnsureActivityHistoryIsImmutable();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnsureActivityHistoryIsImmutable();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(KanbanDbContext).Assembly,
                t => t.Namespace == "KanbanCore.Infrastructure.Persistence.Configurations");
        }

        private void EnsureActivityHistoryIsImmutable()
        {
            if (ChangeTracker.Entries<Activity>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
                throw new InvalidOperationException("Activity history cannot be updated or individually deleted.");
        }
    }
}
