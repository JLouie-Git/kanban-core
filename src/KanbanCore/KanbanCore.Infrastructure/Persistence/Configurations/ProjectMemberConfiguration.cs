using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
    {
        public void Configure(EntityTypeBuilder<ProjectMember> b)
        {
            b.ToTable("ProjectMembers");

            b.HasKey(x => new { x.ProjectId, x.UserId });

            b.Property(x => x.UserId).HasMaxLength(512).IsRequired();
            b.Property(x => x.ProjectRole).HasMaxLength(32).IsRequired();

            b.Property(x => x.IsActive).IsRequired();

            b.Property(x => x.JoinedAt).IsRequired();
            b.Property(x => x.LeftAt);

            b.HasIndex(x => x.UserId);
        }
    }
}
