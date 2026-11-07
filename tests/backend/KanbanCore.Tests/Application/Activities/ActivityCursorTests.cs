using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Tests.Application.Activities;

public sealed class ActivityCursorTests
{
    [Fact]
    public void Decode_BindsAccountStringIdAndRejectsProjectScope()
    {
        var cursor = new ActivityCursor(ActivityCursor.AccountScope, null, Guid.Empty, new(),
            DateTime.UtcNow, Guid.NewGuid(), AccountUserId: "identity-string-id");
        ActivityCursor.Decode(cursor.Encode(), ActivityCursor.AccountScope, null, Guid.Empty, null,
            "identity-string-id").Should().Be(cursor);
        var wrongAccount = () => ActivityCursor.Decode(cursor.Encode(), ActivityCursor.AccountScope,
            null, Guid.Empty, null, "another-account");
        wrongAccount.Should().Throw<ArgumentException>();
        var missingAccount = () => ActivityCursor.Decode(cursor.Encode(), ActivityCursor.AccountScope,
            null, Guid.Empty, null);
        missingAccount.Should().Throw<ArgumentException>();
        var project = () => ActivityCursor.Decode(cursor.Encode(), ActivityCursor.ProjectScope,
            null, Guid.Empty, null, "identity-string-id");
        project.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Decode_BindsEveryFilterAndResourceIdentifier()
    {
        var resourceId = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var filters = new ActivityFilterRequest {
            ActorUserId = "actor", EventType = ActivityEventType.TaskUpdated,
            StartAt = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            EndAt = new(2026, 11, 1, 1, 0, 0, TimeSpan.Zero)
        };
        var cursor = new ActivityCursor("task", parentId, resourceId, filters, DateTime.UtcNow, Guid.NewGuid());
        var encoded = cursor.Encode();
        ActivityCursor.Decode(encoded, "task", parentId, resourceId, filters with { }).Should().Be(cursor);
        foreach (var incompatible in new[] {
            filters with { ActorUserId = "other" }, filters with { ActorUserId = null },
            filters with { EventType = ActivityEventType.TaskCreated },
            filters with { StartAt = filters.StartAt.Value.AddMinutes(-30) },
            filters with { EndAt = null }, filters with { SystemOnly = true }
        }) {
            var decode = () => ActivityCursor.Decode(encoded, "task", parentId, resourceId, incompatible);
            decode.Should().Throw<ArgumentException>();
        }
        var wrongParent = () => ActivityCursor.Decode(encoded, "task", Guid.NewGuid(), resourceId, filters);
        var wrongResource = () => ActivityCursor.Decode(encoded, "task", parentId, Guid.NewGuid(), filters);
        wrongParent.Should().Throw<ArgumentException>();
        wrongResource.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Decode_RejectsInvalidPositionsAndUnsupportedVersions()
    {
        var resourceId = Guid.NewGuid();
        var cursor = new ActivityCursor("project", null, resourceId, new(), DateTime.UtcNow, Guid.NewGuid());
        foreach (var invalid in new[] {
            cursor with { Id = Guid.Empty }, cursor with { OccurredAt = default },
            cursor with { OccurredAt = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc) },
            cursor with { OccurredAt = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified) },
            cursor with { Version = 0 }, cursor with { Version = 2 }
        }) {
            var decode = () => ActivityCursor.Decode(invalid.Encode(), "project", null, resourceId, null);
            decode.Should().Throw<ArgumentException>();
        }
        var oversized = () => ActivityCursor.Decode(new string('A', 8193), "project", null, resourceId, null);
        oversized.Should().Throw<ArgumentException>();
        ActivityCursor.Decode(null, "project", null, resourceId, null).Should().BeNull();
        ActivityCursor.Decode(cursor.Encode(), "project", null, resourceId, null).Should().Be(cursor);
    }
}
