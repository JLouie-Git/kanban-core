using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IProjectRepository
    {
        Task AddAsync(Project project, CancellationToken ct);
        Task<bool> ProjectNameExistsForOwnerAsync(string ownerUserId, string name, CancellationToken ct);
        Task<List<Project>> GetMyProjectAsync(string userId, CancellationToken ct);
        Task<Project?> GetByIdForUserAsync(Guid projectId, string userId, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
