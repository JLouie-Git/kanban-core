using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations;

public sealed class TaskCommentRevisionConfiguration : IEntityTypeConfiguration<TaskCommentRevision>
{
    public void Configure(EntityTypeBuilder<TaskCommentRevision> b)
    {
        b.ToTable("TaskCommentRevisions");
        b.HasKey(r => r.Id);
        b.HasIndex(r => new { r.CommentId, r.RevisionNumber }).IsUnique();
        b.Property(r => r.EditorUserId)
            .HasMaxLength(TaskCommentConstants.AuthorUserIdMaxLength)
            .IsRequired();

        b.Property(r => r.Content)
            .HasMaxLength(TaskCommentConstants.ContentMaxLength)
            .IsRequired();

        b.HasOne<TaskComment>()
            .WithMany()
            .HasForeignKey(r => r.CommentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
