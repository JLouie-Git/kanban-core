using System.Text.Json;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Persistence.Configurations;

public sealed class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> b)
    {
        b.ToTable("Activities");
        b.HasKey(activity => activity.Id);
        b.Property(activity => activity.Scope).IsRequired();
        b.Property(activity => activity.EventType).IsRequired();
        b.Property(activity => activity.Action).IsRequired();
        b.Property(activity => activity.IsSignificantTaskActivity).IsRequired();
        b.Property(activity => activity.EntityType).IsRequired();
        b.Property(activity => activity.EntityId).IsRequired();
        b.Property(activity => activity.ActorUserId).IsRequired(false);
        b.Property(activity => activity.OccurredAt).IsRequired();
        b.Property(activity => activity.ProjectId).IsRequired(false);
        b.Property(activity => activity.BoardId).IsRequired(false);
        b.Property(activity => activity.TaskId).IsRequired(false);
        b.Property(activity => activity.ParentCommentId).IsRequired(false);

        ConfigureSnapshot(b.Property<ActivityEntitySnapshot?>(activity => activity.Entity), isRequired: true);
        ConfigureSnapshot(b.Property(activity => activity.Project), isRequired: false);
        ConfigureSnapshot(b.Property(activity => activity.Board), isRequired: false);
        ConfigureSnapshot(b.Property(activity => activity.Task), isRequired: false);

        b.Property(activity => activity.FieldChanges)
            .HasConversion(
                changes => JsonSerializer.Serialize(changes, (JsonSerializerOptions?)null),
                json => Array.AsReadOnly(JsonSerializer.Deserialize<ActivityFieldChange[]>(json, (JsonSerializerOptions?)null)!))
            .HasColumnType("jsonb")
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<IReadOnlyList<ActivityFieldChange>>(
                (left, right) => left!.SequenceEqual(right!),
                changes => changes.Aggregate(0, (hash, change) => HashCode.Combine(hash, change.GetHashCode())),
                changes => changes));

        // Historical IDs deliberately have no live-entity FKs: deletion must retain
        // both the event and its original hierarchy, actor, and entity snapshots.
        b.HasIndex(activity => new { activity.ProjectId, activity.OccurredAt, activity.Id });
        b.HasIndex(activity => new { activity.BoardId, activity.OccurredAt, activity.Id });
        b.HasIndex(activity => new { activity.TaskId, activity.OccurredAt, activity.Id });
        b.HasIndex(activity => new { activity.Scope, activity.EntityId, activity.OccurredAt, activity.Id });
    }

    private static void ConfigureSnapshot(PropertyBuilder<ActivityEntitySnapshot?> property, bool isRequired)
    {
        property.HasConversion(
                snapshot => JsonSerializer.Serialize(snapshot, (JsonSerializerOptions?)null),
                json => JsonSerializer.Deserialize<ActivityEntitySnapshot>(json, (JsonSerializerOptions?)null))
            .HasColumnType("jsonb")
            .IsRequired(isRequired);
    }
}
