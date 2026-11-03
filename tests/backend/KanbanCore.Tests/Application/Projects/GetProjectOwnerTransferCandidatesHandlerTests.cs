using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class GetProjectOwnerTransferCandidatesHandlerTests
    {
        private const string OwnerId = "owner-user";

        [Fact]
        public async Task HandleAsync_ShouldReturnLightweightCandidateDtos()
        {
            var projectId = Guid.NewGuid();
            var currentUser = new Mock<ICurrentUser>();
            var projectRepository = new Mock<IProjectRepository>();
            var projectMemberRepository = new Mock<IProjectMemberRepository>();
            var request = new GetProjectOwnerTransferCandidatesRequest("grace", 1, 5);
            var repositoryResponse = new PagedResponse<ProjectMemberReadModel>(
                new List<ProjectMemberReadModel>
                {
                    new(
                        "grace-user",
                        "Grace Hopper",
                        "grace",
                        "grace@example.com",
                        "Member",
                        DateTime.UtcNow,
                        null,
                        true)
                },
                1,
                5,
                1,
                1);

            currentUser.Setup(x => x.UserId).Returns(OwnerId);
            projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            projectMemberRepository.Setup(x => x.GetOwnerTransferCandidatesAsync(projectId, 1, 5, true, "grace", It.IsAny<CancellationToken>()))
                .ReturnsAsync(repositoryResponse);

            var handler = new GetProjectOwnerTransferCandidatesHandler(
                projectRepository.Object,
                projectMemberRepository.Object,
                currentUser.Object);

            var result = await handler.HandleAsync(projectId, request, CancellationToken.None);

            result.Items.Should().ContainSingle()
                .Which.Should().BeEquivalentTo(new AvailableUserDto(
                    "grace-user",
                    "Grace Hopper",
                    "grace@example.com",
                    "grace"));
        }
    }
}
