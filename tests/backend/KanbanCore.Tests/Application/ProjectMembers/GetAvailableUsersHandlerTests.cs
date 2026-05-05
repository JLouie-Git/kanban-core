using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class GetAvailableUsersHandlerTests
    {
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetAvailableUsersHandler _handler;

        private const string OwnerId = "owner-user";

        public GetAvailableUsersHandlerTests()
        {
            _projectRepository = new Mock<IProjectRepository>();
            _userService = new Mock<IUserService>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new GetAvailableUsersHandler(
                _projectRepository.Object,
                _userService.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnAvailableUsers_WhenProjectIsOwnedAndActive()
        {
            var projectId = Guid.NewGuid();
            var request = new GetAvailableUsersRequest(projectId, "test", 1, 10);
            var expected = new PagedResponse<AvailableUserDto>(
                new List<AvailableUserDto> { new("eligible", "Eligible User", "eligible", "eligible@test.com") },
                1,
                10,
                1,
                1);

            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _userService.Setup(x => x.GetAvailableUsersForProjectAsync(projectId, "test", 1, 10, It.IsAny<CancellationToken>()))
                .ReturnsAsync(expected);

            var result = await _handler.HandleAsync(request, CancellationToken.None);

            result.Should().BeEquivalentTo(expected);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenRequestorDoesNotOwnProject()
        {
            var projectId = Guid.NewGuid();
            var request = new GetAvailableUsersRequest(projectId, null, 1, 10);

            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var projectId = Guid.NewGuid();
            var request = new GetAvailableUsersRequest(projectId, null, 1, 10);

            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));

            var act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");
        }
    }
}
