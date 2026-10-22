using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain;

public sealed class TaskCommentTests
{
    [Fact]
    public void Revision_PreservesContentBeforeEdit()
    {
        var comment = new TaskComment(Guid.NewGuid(), "author", "Original");
        var revision = new TaskCommentRevision(comment);
        comment.UpdateContent("Changed");

        revision.Id.Should().NotBeEmpty();
        revision.CommentId.Should().Be(comment.Id);
        revision.Content.Should().Be("Original");
        revision.EditorUserId.Should().Be("author");
        revision.RevisionNumber.Should().Be(1);
        comment.RevisionCount.Should().Be(1);
        new TaskCommentRevision(comment).RevisionNumber.Should().Be(2);
        revision.ReplacedAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void ReplyToReply_UsesOriginalRoot()
    {
        var root = new TaskComment(Guid.NewGuid(), "author", " Root ");
        var reply = new TaskComment(root.TaskId, "member", "Reply", root);
        var nested = new TaskComment(root.TaskId, "author", "Another reply", reply);

        root.Content.Should().Be("Root");
        root.ParentCommentId.Should().BeNull();
        reply.ParentCommentId.Should().Be(root.Id);
        nested.ParentCommentId.Should().Be(root.Id);
        root.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        root.UpdatedAt.Should().Be(root.CreatedAt);
    }

    [Fact]
    public void ParentFromAnotherTask_IsRejected()
    {
        var parent = new TaskComment(Guid.NewGuid(), "author", "Root");
        var act = () => new TaskComment(Guid.NewGuid(), "author", "Reply", parent);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public void EmptyContent_IsRejectedOnCreateAndUpdate(string? content)
    {
        var create = () => new TaskComment(Guid.NewGuid(), "author", content!);
        create.Should().Throw<ArgumentException>();
        var comment = new TaskComment(Guid.NewGuid(), "author", "Original");
        var update = () => comment.UpdateContent(content!);
        update.Should().Throw<ArgumentException>();
        comment.Content.Should().Be("Original");
        comment.RevisionCount.Should().Be(0);
    }

    [Fact]
    public void ContentLength_IsEnforcedOnCreateAndUpdate()
    {
        var content = new string('a', TaskCommentConstants.ContentMaxLength);
        var comment = new TaskComment(Guid.NewGuid(), "author", content);
        var create = () => new TaskComment(Guid.NewGuid(), "author", content + "a");
        var update = () => comment.UpdateContent(content + "a");
        create.Should().Throw<ArgumentException>();
        update.Should().Throw<ArgumentException>();
        comment.UpdateContent(" Updated ");
        comment.Content.Should().Be("Updated");
        comment.UpdatedAt.Should().BeOnOrAfter(comment.CreatedAt);
    }
}
