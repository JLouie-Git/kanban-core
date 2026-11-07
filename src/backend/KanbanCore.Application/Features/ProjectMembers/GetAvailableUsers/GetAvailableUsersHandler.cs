using KanbanCore.Application.Features.Projects.Common;
﻿using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers
{
    public sealed class GetAvailableUsersHandler
    {
        private readonly IProjectRepository _projectRepository;
        private readonly IUserService _userService;
        private readonly ICurrentUser _currentUser;

        public GetAvailableUsersHandler(IProjectRepository projectRepository, IUserService userService, ICurrentUser currentUser)
        {
            _projectRepository = projectRepository;
            _userService = userService;
            _currentUser = currentUser;
        }

        public async Task<PagedResponse<AvailableUserDto>> HandleAsync(GetAvailableUsersRequest request, CancellationToken ct)
        {
            var requestor = _currentUser.UserId;

            var pagination = new PaginationRequest(request.Page, request.PageSize);
            PaginationValidator.Validate(pagination);

            ValidationHelper.EnsureIdProvided(request.ProjectId, nameof(request.ProjectId), "Project");

            var projectStatus = await _projectRepository.GetProjectAccessAsync(request.ProjectId, requestor, ct);
            ProjectAccessChecks.EnsureOwnedProject(projectStatus);

            if (!projectStatus.IsActive)
                throw new ConflictException("Project is inactive.");

            return await _userService.GetAvailableUsersForProjectAsync(
                request.ProjectId,
                request.Search,
                request.Page,
                request.PageSize,
                ct
            );
        }
    }
}
