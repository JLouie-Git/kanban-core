using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations
{
    public sealed class TaskCommentConfiguration : IEntityTypeConfiguration<TaskComment>
    {
        private const string IsRootPropertyName = "IsRoot";
        private const string ParentIsRootPropertyName = "ParentIsRoot";

        public void Configure(EntityTypeBuilder<TaskComment> b)
        {
            b.ToTable("TaskComments", table =>
            {
                table.HasCheckConstraint("CK_TaskComments_Content", "\"Content\" ~ '[^[:space:]]'");

                table.HasCheckConstraint("CK_TaskComments_NotSelfParent", "\"ParentCommentId\" IS NULL OR \"ParentCommentId\" <> \"Id\"");
            });

            b.HasKey(c => c.Id);

            // The parent FK must target a root. Generated values keep this invariant
            // enforceable even when concurrent inserts bypass the application.
            b.Property<bool>(IsRootPropertyName)
                .HasComputedColumnSql("""
                    "ParentCommentId" IS NULL
                    """, stored: true)
                .ValueGeneratedOnAdd();

            b.Property<bool>(ParentIsRootPropertyName)
                .HasComputedColumnSql("TRUE", stored: true);

            b.HasAlternateKey(nameof(TaskComment.TaskId), nameof(TaskComment.Id), IsRootPropertyName);

            b.Property(c => c.AuthorUserId)
                .HasMaxLength(TaskCommentConstants.AuthorUserIdMaxLength)
                .IsRequired();

            b.Property(c => c.Content)
                .HasMaxLength(TaskCommentConstants.ContentMaxLength)
                .IsRequired();

            b.Property(c => c.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();

            b.HasOne<TaskItem>()
                .WithMany()
                .HasForeignKey(c => c.TaskId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<TaskComment>()
                .WithMany()
                .HasPrincipalKey(nameof(TaskComment.TaskId), nameof(TaskComment.Id), IsRootPropertyName)
                .HasForeignKey(nameof(TaskComment.TaskId), nameof(TaskComment.ParentCommentId), ParentIsRootPropertyName)
                .OnDelete(DeleteBehavior.NoAction);

            b.HasIndex(c => new { c.TaskId, c.ParentCommentId, c.CreatedAt, c.Id });

            b.HasIndex(c => c.AuthorUserId);
        }
    }
}
