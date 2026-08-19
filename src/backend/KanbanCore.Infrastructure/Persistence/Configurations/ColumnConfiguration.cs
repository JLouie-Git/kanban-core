using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class ColumnConfiguration : IEntityTypeConfiguration<Column>
    {
        public void Configure(EntityTypeBuilder<Column> b)
        {
            b.ToTable("Columns");

            b.HasKey(c => c.Id);
            b.HasAlternateKey(c => new { c.BoardId, c.Id });

            b.Property(c => c.BoardId)
                .IsRequired();

            b.Property(c => c.Name)
                .HasMaxLength(ColumnConstants.NameMaxLength)
                .IsRequired();

            b.Property(c => c.NormalizedName)
                .HasMaxLength(ColumnConstants.NameMaxLength)
                .IsRequired();

            b.Property(c => c.Order)
                .IsRequired();

            b.Property(c => c.IsActive).HasDefaultValue(true).IsRequired();

            b.Property(c => c.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();

            b.HasOne(c => c.Board)
                .WithMany(b => b.Columns)
                .HasForeignKey(c => c.BoardId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(c => new { c.BoardId, c.NormalizedName })
                .IsUnique();

            b.HasIndex(c => new { c.BoardId, c.Order })
                .IsUnique();
        }
    }
}
