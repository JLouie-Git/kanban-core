using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class StatusConfiguration : IEntityTypeConfiguration<Status>
    {
        public void Configure(EntityTypeBuilder<Status> b)
        {
            b.ToTable("Statuses");

            b.HasKey(s => s.Id);
            b.HasAlternateKey(s => new { s.BoardId, s.Id });

            b.Property(s => s.BoardId)
                .IsRequired();

            b.Property(s => s.Name)
                .HasMaxLength(StatusConstants.NameMaxLength)
                .IsRequired();

            b.Property(s => s.NormalizedName)
                .HasMaxLength(StatusConstants.NameMaxLength)
                .IsRequired();

            b.Property(s => s.IsActive).HasDefaultValue(true).IsRequired();

            b.Property(s => s.IsCompleted).HasDefaultValue(false).IsRequired();

            b.Property(s => s.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();

            b.HasOne(s => s.Board)
                .WithMany(b => b.Statuses)
                .HasForeignKey(s => s.BoardId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(s => new { s.BoardId, s.NormalizedName })
                .IsUnique();
        }
    }
}
