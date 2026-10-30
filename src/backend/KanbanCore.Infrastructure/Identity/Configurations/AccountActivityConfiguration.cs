using System.Text.Json;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KanbanCore.Infrastructure.Identity.Configurations;

public sealed class AccountActivityConfiguration : IEntityTypeConfiguration<AccountActivity>
{
    public void Configure(EntityTypeBuilder<AccountActivity> builder)
    {
        builder.ToTable("AccountActivities");
        builder.HasKey(activity => activity.Id);
        builder.Property(activity => activity.EventType).IsRequired();
        builder.Property(activity => activity.Action).IsRequired();
        builder.Property(activity => activity.UserId).IsRequired();
        builder.Property(activity => activity.ActorUserId).IsRequired(false);
        builder.Property(activity => activity.OccurredAt).IsRequired();
        builder.Property(activity => activity.FieldChanges)
            .HasConversion(
                changes => JsonSerializer.Serialize(changes, (JsonSerializerOptions?)null),
                json => Array.AsReadOnly(JsonSerializer.Deserialize<ActivityFieldChange[]>(json, (JsonSerializerOptions?)null)!))
            .HasColumnType("jsonb")
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<IReadOnlyList<ActivityFieldChange>>(
                (left, right) => left!.SequenceEqual(right!),
                changes => changes.Aggregate(0, (hash, change) => HashCode.Combine(hash, change.GetHashCode())),
                changes => changes));

        // Historical user IDs have no live foreign keys: deleting an account must retain its history.
        builder.HasIndex(activity => new { activity.UserId, activity.OccurredAt, activity.Id });
    }
}
