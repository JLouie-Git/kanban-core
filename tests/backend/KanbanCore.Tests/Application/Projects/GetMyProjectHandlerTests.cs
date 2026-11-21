using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class GetMyProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetMyProjectHandler _handler;

        private readonly string _userId = "User-123";

        public GetMyProjectHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new GetMyProjectHandler(_repository.Object, _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetProjects()
        {
            var projectA = new Project("Project A", "Description A", _userId);
            var projectB = new Project("Project B", "Description B", _userId);

            _repository.Setup(x => x.GetMyProjectOverviewsAsync(_userId, 1, 20, false, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectListItemReadModel>(
                    new[]
                    {
                        new ProjectListItemReadModel(projectA.Id, projectA.Name, projectA.Description, projectA.IsActive, projectA.UpdatedAt, 0, 1),
                        new ProjectListItemReadModel(projectB.Id, projectB.Name, projectB.Description, projectB.IsActive, projectB.UpdatedAt, 0, 1)
                    },
                    1,
                    20,
                    2,
                    1));

            var result = await _handler.HandleAsync(new PaginationRequest(), false, null, null, CancellationToken.None);

            result.Items.Should().HaveCount(2);
            result.Page.Should().Be(1);
            result.PageSize.Should().Be(20);
            result.TotalCount.Should().Be(2);

            result.Items[0].Should().BeEquivalentTo(new GetMyProjectResponse(
                projectA.Id,
                projectA.Name,
                projectA.Description,
                projectA.IsActive,
                projectA.UpdatedAt,
                0,
                1
            ));

            result.Items[1].Should().BeEquivalentTo(new GetMyProjectResponse(
                projectB.Id,
                projectB.Name,
                projectB.Description,
                projectB.IsActive,
                projectB.UpdatedAt,
                0,
                1
            ));

            _repository.Verify(x => x.GetMyProjectOverviewsAsync(_userId, 1, 20, false, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldUseRequestedPagination()
        {
            _repository.Setup(x => x.GetMyProjectOverviewsAsync(_userId, 2, 5, false, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectListItemReadModel>(
                    Array.Empty<ProjectListItemReadModel>(),
                    2,
                    5,
                    12,
                    3));

            var result = await _handler.HandleAsync(new PaginationRequest(2, 5), false, null, null, CancellationToken.None);

            result.Page.Should().Be(2);
            result.PageSize.Should().Be(5);
            result.TotalCount.Should().Be(12);
            result.TotalPages.Should().Be(3);

            _repository.Verify(x => x.GetMyProjectOverviewsAsync(_userId, 2, 5, false, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldIncludeProjectsVisibleToInactiveFormerMember()
        {
            const string formerMemberId = "Former-User";

            var ownedProject = new Project("Owned Project", "Owned Description", formerMemberId);
            var formerMemberProject = new Project("Former Member Project", "Description", "Owner-User");
            formerMemberProject.AddMember(formerMemberId);
            formerMemberProject.RemoveMember(formerMemberId);

            _currentUser.Setup(x => x.UserId).Returns(formerMemberId);
            _repository.Setup(x => x.GetMyProjectOverviewsAsync(formerMemberId, 1, 20, false, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectListItemReadModel>(
                    new[]
                    {
                        new ProjectListItemReadModel(ownedProject.Id, ownedProject.Name, ownedProject.Description, ownedProject.IsActive, ownedProject.UpdatedAt, 0, 1),
                        new ProjectListItemReadModel(formerMemberProject.Id, formerMemberProject.Name, formerMemberProject.Description, formerMemberProject.IsActive, formerMemberProject.UpdatedAt, 0, 1)
                    },
                    1,
                    20,
                    2,
                    1));

            var result = await _handler.HandleAsync(new PaginationRequest(), false, null, null, CancellationToken.None);

            result.Items.Should().BeEquivalentTo(new[]
            {
                new GetMyProjectResponse(
                    ownedProject.Id,
                    ownedProject.Name,
                    ownedProject.Description,
                    ownedProject.IsActive,
                    ownedProject.UpdatedAt,
                    0,
                    1),
                new GetMyProjectResponse(
                    formerMemberProject.Id,
                    formerMemberProject.Name,
                    formerMemberProject.Description,
                    formerMemberProject.IsActive,
                    formerMemberProject.UpdatedAt,
                    0,
                    1)
            });

            _repository.Verify(x => x.GetMyProjectOverviewsAsync(formerMemberId, 1, 20, false, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetNoProjects()
        {
            _repository.Setup(x => x.GetMyProjectOverviewsAsync(_userId, 1, 20, false, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PagedResponse<ProjectListItemReadModel>(
                    Array.Empty<ProjectListItemReadModel>(),
                    1,
                    20,
                    0,
                    0));

            var result = await _handler.HandleAsync(new PaginationRequest(), false, null, null, CancellationToken.None);

            result.Items.Should().BeEmpty();
            result.TotalCount.Should().Be(0);

            _repository.Verify(x => x.GetMyProjectOverviewsAsync(_userId, 1, 20, false, null, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenPaginationIsInvalid()
        {
            var act = async () => await _handler.HandleAsync(new PaginationRequest(0, 20), false, null, null, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentOutOfRangeException>()
                .WithMessage("*Page must be greater than or equal to 1*");
        }
    }
}
