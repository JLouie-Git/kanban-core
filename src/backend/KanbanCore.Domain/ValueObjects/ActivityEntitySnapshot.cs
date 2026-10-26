using KanbanCore.Domain.Common;

namespace KanbanCore.Domain.ValueObjects;

/// <summary>Historical subject or context data, independent of a live entity.</summary>
public sealed record ActivityEntitySnapshot
{
    // Strings also accommodate Identity user IDs and project membership IDs.
    public string Id { get; }
    public string? Name { get; }
    public string? Description { get; }

    public ActivityEntitySnapshot(string id, string? name = null, string? description = null)
    {
        DomainGuard.AgainstNullOrWhiteSpace(id, nameof(id), "Entity ID is required.");

        if (name is not null)
            DomainGuard.AgainstNullOrWhiteSpace(name, nameof(name), "Snapshot name cannot be blank.");

        Id = id;
        Name = name;
        Description = description;
    }
}
