using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class StatusConfiguration : IEntityTypeConfiguration<Status>
    {
        public void Configure(EntityTypeBuilder<Status> b)
        {
            b.ToTable("Statuses", table => table.HasCheckConstraint("CK_Statuses_Outcome", "\"Outcome\" IN (0, 1, 2, 3)"));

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

            b.Property(s => s.Outcome).HasConversion<int>().HasDefaultValue(StatusOutcome.None).IsRequired();
            b.Property(s => s.Order).IsRequired();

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

            b.HasIndex(s => new { s.BoardId, s.Order })
                .IsUnique();
        }
    }
}
