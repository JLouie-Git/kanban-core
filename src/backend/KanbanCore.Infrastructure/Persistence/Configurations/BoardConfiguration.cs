using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class BoardConfiguration : IEntityTypeConfiguration<Board>
    {
        public void Configure(EntityTypeBuilder<Board> b)
        {
            b.ToTable("Boards");

            b.HasKey(b => b.Id);

            b.Property(b => b.ProjectId)
                .IsRequired();

            b.Property(b => b.Name)
                .HasMaxLength(BoardConstants.NameMaxLength)
                .IsRequired();
            b.Property(b => b.NormalizedName)
                .HasMaxLength(BoardConstants.NameMaxLength)
                .IsRequired();
            b.Property(b => b.Description)
                .HasMaxLength(BoardConstants.DescriptionMaxLength);

            b.Property(b => b.IsActive)
                .IsRequired();

            b.Property(b => b.StartDate);
            b.Property(b => b.EndDate);

            b.Property(b => b.CreatedAt)
                .IsRequired();
            b.Property(b => b.UpdatedAt)
                .IsRequired();

            b.Property(b => b.DeactivatedAt);
            b.Property(b => b.CompletedAt).HasColumnType("timestamp with time zone");

            // Concurrency
            b.Property(b => b.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();

            // Index
            b.HasIndex(b => b.ProjectId);

            b.HasIndex(b => new { b.ProjectId, b.NormalizedName })
                .IsUnique();
        }
    }
}
