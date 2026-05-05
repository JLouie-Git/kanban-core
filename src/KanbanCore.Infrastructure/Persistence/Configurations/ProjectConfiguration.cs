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

            b.HasKey(p => p.Id);
            b.Property(p => p.Name).HasMaxLength(ProjectConstants.NameMaxLength).IsRequired();
            b.Property(p => p.NormalizedName).HasMaxLength(ProjectConstants.NameMaxLength).IsRequired();
            b.Property(p => p.Description).HasMaxLength(ProjectConstants.DescriptionMaxLength).IsRequired();
            b.Property(p => p.OwnerUserId).IsRequired();

            b.Property(p => p.IsActive).IsRequired();

            b.Property(p => p.StartDate);
            b.Property(p => p.EndDate);

            b.Property(p => p.CreatedAt).IsRequired();
            b.Property(p => p.UpdatedAt).IsRequired();

            b.Property(p => p.DeactivatedAt);

            b.HasMany(p => p.Members)
                .WithOne(m => m.Project)
                .HasForeignKey(m => m.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasMany(p => p.Boards)
                .WithOne(b => b.Project)
                .HasForeignKey(b => b.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(p => new { p.OwnerUserId, p.NormalizedName })
                .IsUnique();

            // Concurrency
            b.Property(p => p.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();
        }
    }
}
