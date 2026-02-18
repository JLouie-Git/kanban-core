using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Interfaces
{
    public interface IProjectRepository
    {
        Task AddAsync(Project project, CancellationToken ct);
        Task<bool> ProjectNameExistsForOwnerAsync(string ownerUserId, string name, CancellationToken ct);
        Task<List<Project>> GetOwnProjectAsync(string userId, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
