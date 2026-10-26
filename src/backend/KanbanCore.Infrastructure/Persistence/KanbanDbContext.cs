using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Persistence
{
    public class KanbanDbContext : DbContext
    {
        public KanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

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

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(KanbanDbContext).Assembly,
                t => t.Namespace == "KanbanCore.Infrastructure.Persistence.Configurations");
        }
    }
}
