using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Infrastructure.Persistence
{
    public class KanbanDbContext : DbContext
    {
        public KanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

        public DbSet<Project> Projects => Set<Project>();
        public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(KanbanDbContext).Assembly, 
                t => t.Namespace == "KanbanCore.Infrastructure.Persistence.Configurations");
        }
    }
}
