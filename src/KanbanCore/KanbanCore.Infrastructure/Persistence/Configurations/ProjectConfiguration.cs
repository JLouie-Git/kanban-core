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
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Description).HasMaxLength(1024).IsRequired();
            b.Property(x => x.OwnerUserId).HasMaxLength(512).IsRequired();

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
