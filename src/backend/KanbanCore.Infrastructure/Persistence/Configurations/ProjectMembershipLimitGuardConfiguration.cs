using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class ProjectMembershipLimitGuardConfiguration : IEntityTypeConfiguration<ProjectMembershipLimitGuard>
    {
        public void Configure(EntityTypeBuilder<ProjectMembershipLimitGuard> b)
        {
            b.ToTable("ProjectMembershipLimitGuards");

            b.HasKey(x => x.UserId);

            b.Property(x => x.UserId).HasMaxLength(512).IsRequired();
            b.Property(x => x.UpdatedAt).IsRequired();
        }
    }
}
