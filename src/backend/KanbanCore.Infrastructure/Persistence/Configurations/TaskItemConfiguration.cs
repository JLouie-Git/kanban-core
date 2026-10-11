using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public class TaskItemConfiguration : IEntityTypeConfiguration<TaskItem>
    {
        public void Configure(EntityTypeBuilder<TaskItem> b)
        {
            b.ToTable("Tasks");

            b.HasKey(t => t.Id);

            b.Property(t => t.BoardId)
                .IsRequired();

            b.Property(t => t.ColumnId)
                .IsRequired();

            b.Property(t => t.StatusId)
                .IsRequired();

            b.Property(t => t.Title)
                .HasMaxLength(TaskConstants.TitleMaxLength)
                .IsRequired();

            b.Property(t => t.NormalizedTitle)
                .HasMaxLength(TaskConstants.TitleMaxLength)
                .IsRequired();

            b.Property(t => t.Description)
                .HasMaxLength(TaskConstants.DescriptionMaxLength);

            b.Property(t => t.AssigneeUserId);

            b.Property(t => t.Order)
                .IsRequired();

            b.Property(t => t.DueDate)
                .IsRequired();

            b.Property(t => t.CompletedAt).HasColumnType("timestamp with time zone");

            b.Property(t => t.CreatedAt)
                .IsRequired();

            b.Property(t => t.UpdatedAt)
                .IsRequired();

            b.Property(t => t.IsActive).HasDefaultValue(true).IsRequired();

            b.Property(t => t.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();

            b.HasOne(t => t.Board)
                .WithMany(b => b.TaskItems)
                .HasForeignKey(t => t.BoardId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(t => t.Column)
                .WithMany(c => c.TaskItems)
                .HasPrincipalKey(c => new { c.BoardId, c.Id })
                .HasForeignKey(t => new { t.BoardId, t.ColumnId })
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.Status)
                .WithMany(s => s.TaskItems)
                .HasPrincipalKey(s => new { s.BoardId, s.Id })
                .HasForeignKey(t => new { t.BoardId, t.StatusId })
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(t => new { t.BoardId, t.NormalizedTitle })
                .IsUnique();

            b.HasIndex(t => new { t.ColumnId, t.Order })
                .IsUnique();
        }
    }
}
