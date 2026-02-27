using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class ProjectConfiguration : IEntityTypeConfiguration<Project>
    {
        public void Configure(EntityTypeBuilder<Project> b)
        {
            b.ToTable("Projects");

            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(ProjectConstants.NameMaxLength).IsRequired();
            b.Property(x => x.Description).HasMaxLength(ProjectConstants.DescriptionMaxLength).IsRequired();
            b.Property(x => x.OwnerUserId).IsRequired();

            b.Property(x => x.IsActive).IsRequired();

            b.Property(x => x.StartDate);
            b.Property(x => x.EndDate);

            b.Property(x => x.CreatedAt).IsRequired();
            b.Property(x => x.UpdatedAt).IsRequired();

            b.Property(x => x.DeactivatedAt);

            b.HasMany(x => x.Members)
                .WithOne(m => m.Project)
                .HasForeignKey(m => m.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => new { x.OwnerUserId, x.Name }).IsUnique();

            // Concurrency
            b.Property(p => p.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();
        }
    }
}
