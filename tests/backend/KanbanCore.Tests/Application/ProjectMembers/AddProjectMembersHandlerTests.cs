using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.AddMembersBulk;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class AddProjectMembersHandlerTests
    {
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<IProjectAccessService> _projectAccessService;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly AddProjectMembersHandler _handler;

        private const string OwnerId = "owner-user";

        public AddProjectMembersHandlerTests()
        {
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _projectAccessService = new Mock<IProjectAccessService>();
            _userService = new Mock<IUserService>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new AddProjectMembersHandler(
                _projectMemberRepository.Object,
                _projectRepository.Object,
                _projectAccessService.Object,
                _userService.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnPerUserStatuses_ForMixedEligibility()
        {
            var project = CreateOwnedProject();
            project.AddMember("already-member");
            project.AddMember("former-member");
            project.RemoveMember("former-member");

            var requestedIds = new[]
            {
                "eligible-user",
                "already-member",
                "former-member",
                "inactive-user",
                "admin-user",
                OwnerId,
                "missing-user",
                "limit-user",
                "eligible-user"
            };

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetExistingUsersStatusAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExistingUserStatusDto>
                {
                    new("eligible-user", true, false),
                    new("already-member", true, false),
                    new("former-member", true, false),
                    new("inactive-user", false, false),
                    new("admin-user", true, true),
                    new(OwnerId, true, false),
                    new("limit-user", true, false)
                });
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(
                    It.Is<IReadOnlyCollection<string>>(ids =>
                        ids.Contains("eligible-user") &&
                        ids.Contains("admin-user") &&
                        ids.Contains("limit-user") &&
                        !ids.Contains("already-member") &&
                        !ids.Contains("former-member")),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, int>
                {
                    ["limit-user"] = Constants.MaxProjects
                });
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, "eligible-user", Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .Callback<Project, string, int, CancellationToken>((p, userId, _, _) => p.AddMember(userId))
                .ReturnsAsync(true);
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, "admin-user", Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .Callback<Project, string, int, CancellationToken>((p, userId, _, _) => p.AddMember(userId))
                .ReturnsAsync(true);

            var result = await _handler.HandleAsync(project.Id, new AddProjectMembersRequest(requestedIds), CancellationToken.None);

            result.Results.Should().BeEquivalentTo(new[]
            {
                new AddProjectMemberResult("eligible-user", AddProjectMemberStatus.Added),
                new AddProjectMemberResult("already-member", AddProjectMemberStatus.AlreadyMember),
                new AddProjectMemberResult("former-member", AddProjectMemberStatus.ReactivateRequired),
                new AddProjectMemberResult("inactive-user", AddProjectMemberStatus.Inactive),
                new AddProjectMemberResult("admin-user", AddProjectMemberStatus.Added),
                new AddProjectMemberResult(OwnerId, AddProjectMemberStatus.CannotAddOwner),
                new AddProjectMemberResult("missing-user", AddProjectMemberStatus.NotFound),
                new AddProjectMemberResult("limit-user", AddProjectMemberStatus.ProjectLimitReached)
            });

            project.Members.Should().Contain(x => x.UserId == "eligible-user" && x.IsActive);
            project.Members.Should().Contain(x => x.UserId == "admin-user" && x.IsActive);
            project.Members.Single(x => x.UserId == "former-member").IsActive.Should().BeFalse();
            _projectMemberRepository.Verify(x => x.AddMemberIfWithinProjectLimitAsync(project, "eligible-user", Constants.MaxProjects, It.IsAny<CancellationToken>()), Times.Once);
            _projectMemberRepository.Verify(x => x.AddMemberIfWithinProjectLimitAsync(project, "admin-user", Constants.MaxProjects, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldMapConflictToAlreadyMember_WhenConcurrentInsertWonRace()
        {
            var project = CreateOwnedProject();
            var latestProject = CreateOwnedProject(project.Id);
            latestProject.AddMember("race-user");

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetExistingUsersStatusAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExistingUserStatusDto>
                {
                    new("race-user", true, false),
                    new("other-user", true, false)
                });
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, int>());
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, "race-user", Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("duplicate"));
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, "other-user", Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("duplicate"));
            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersNoTrackingAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(latestProject);

            var result = await _handler.HandleAsync(
                project.Id,
                new AddProjectMembersRequest(new[] { "race-user", "other-user" }),
                CancellationToken.None);

            result.Results.Should().BeEquivalentTo(new[]
            {
                new AddProjectMemberResult("race-user", AddProjectMemberStatus.AlreadyMember),
                new AddProjectMemberResult("other-user", AddProjectMemberStatus.Conflict)
            });
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = CreateOwnedProject();

            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = () => _handler.HandleAsync(
                project.Id,
                new AddProjectMembersRequest(new[] { "eligible-user" }),
                CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _userService.Verify(x => x.GetExistingUsersStatusAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectMemberRepository.Verify(x => x.GetJoinedProjectCountsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldReportProjectLimit_WhenAtomicAddRejectsEligibleUser()
        {
            var project = CreateOwnedProject();
            const string memberId = "eligible-user";
            _projectAccessService.Setup(x => x.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _userService.Setup(x => x.GetExistingUsersStatusAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExistingUserStatusDto> { new(memberId, true, false) });
            _projectMemberRepository.Setup(x => x.GetJoinedProjectCountsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, int>());
            _projectMemberRepository.Setup(x => x.AddMemberIfWithinProjectLimitAsync(project, memberId, Constants.MaxProjects, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var result = await _handler.HandleAsync(
                project.Id,
                new AddProjectMembersRequest(new[] { memberId }),
                CancellationToken.None);

            result.Results.Should().ContainSingle()
                .Which.Should().Be(new AddProjectMemberResult(memberId, AddProjectMemberStatus.ProjectLimitReached));
            project.Members.Should().NotContain(member => member.UserId == memberId);
            _projectRepository.Verify(
                x => x.GetByIdForOwnedProjectWithMembersNoTrackingAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        private static Project CreateOwnedProject(Guid? projectId = null)
        {
            var project = new Project("Project", "Description", OwnerId);

            if (projectId.HasValue)
            {
                typeof(Project).GetProperty(nameof(Project.Id))!.SetValue(project, projectId.Value);
            }

            return project;
        }
    }
}
