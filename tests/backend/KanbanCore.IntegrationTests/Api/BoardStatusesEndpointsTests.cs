using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardStatusesEndpointsTests : ApiEndpointTestBase
    {
        public BoardStatusesEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task UpdateStatusActiveStateEndpoint_ShouldRequireOwnerAuthorization()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var anonymousClient = CreateClient(factory);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var inactiveMemberClient = CreateClient(factory);
            using var adminClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);
            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);
            var inactiveMember = await RegisterAsync(inactiveMemberClient);
            Authenticate(inactiveMemberClient, inactiveMember.Token);
            var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
            Authenticate(adminClient, admin.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Status lifecycle authorization"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var status = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            (await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(inactiveMember.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ownerClient.DeleteAsync(
                $"/api/projects/{project.Id}/members/{inactiveMember.UserId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

            var endpoint = $"/api/boards/{board.Id}/statuses/{status.Id}/active-state";
            var request = new UpdateStatusActiveStateRequest(false, status.Version);

            (await anonymousClient.PatchAsJsonAsync(endpoint, request)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized);
            (await memberClient.PatchAsJsonAsync(endpoint, request)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await inactiveMemberClient.PatchAsJsonAsync(endpoint, request)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await adminClient.PatchAsJsonAsync(endpoint, request)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await ownerClient.PatchAsJsonAsync(endpoint, request)).StatusCode
                .Should().Be(HttpStatusCode.NoContent);
        }

        [Fact]
        public async Task UpdateStatusActiveStateEndpoint_ShouldEnforceLifecycleAndConcurrencyRules()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);
            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Status lifecycle rules"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var status = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));
            var endpoint = $"/api/boards/{board.Id}/statuses/{status.Id}/active-state";

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(true, status.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(false, status.Version + 1))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(false, status.Version))).StatusCode
                .Should().Be(HttpStatusCode.NoContent);

            uint inactiveStatusVersion;
            await using (var db = CreateKanbanDbContext())
            {
                inactiveStatusVersion = await db.Statuses
                    .Where(existingStatus => existingStatus.Id == status.Id)
                    .Select(existingStatus => existingStatus.Version)
                    .SingleAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(false, inactiveStatusVersion))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedStatus = await db.Statuses.SingleAsync(existingStatus => existingStatus.Id == status.Id);
                persistedStatus.SetActiveState(true);
                var persistedBoard = await db.Boards.SingleAsync(existingBoard => existingBoard.Id == board.Id);
                persistedBoard.Deactivate();
                await db.SaveChangesAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(false, inactiveStatusVersion))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedBoard = await db.Boards.SingleAsync(existingBoard => existingBoard.Id == board.Id);
                persistedBoard.Activate();
                var persistedProject = await db.Projects.SingleAsync(existingProject => existingProject.Id == project.Id);
                persistedProject.Deactivate();
                await db.SaveChangesAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateStatusActiveStateRequest(false, inactiveStatusVersion))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task CreateStatusEndpoint_ShouldCreateStatusValidateRulesAndPersist()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var otherClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var otherUser = await RegisterAsync(otherClient);
            Authenticate(otherClient, otherUser.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("  Open  "));

            open.BoardId.Should().Be(board.Id);
            open.Name.Should().Be("Open");

            var duplicateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("open"));

            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var missingNameResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("   "));

            missingNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var tooLongNameResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest(new string('A', 26)));

            tooLongNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var ownerOnlyResponse = await otherClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Owner Only"));

            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.Statuses
                .AsNoTracking()
                .Where(status => status.BoardId == board.Id)
                .SingleAsync();

            persisted.Id.Should().Be(open.Id);
            persisted.Name.Should().Be("Open");
            persisted.NormalizedName.Should().Be("OPEN");
        }

        [Fact]
        public async Task CreateStatusEndpoint_ShouldEnforceNameUniqueness_ForConcurrentCreates()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var createFirst = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Review"));
            var createSecond = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("review"));

            var responses = await Task.WhenAll(createFirst, createSecond);

            responses.Select(response => response.StatusCode)
                .Should()
                .BeEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });

            await using var verifyDb = CreateKanbanDbContext();
            var persistedCount = await verifyDb.Statuses
                .AsNoTracking()
                .CountAsync(status => status.BoardId == board.Id);

            persistedCount.Should().Be(1);
        }

        [Fact]
        public async Task UpdateStatusEndpoint_ShouldUpdateValidateAndHandleConflicts()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var otherClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var otherUser = await RegisterAsync(otherClient);
            Authenticate(otherClient, otherUser.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var done = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Done"));

            var ownerOnlyResponse = await otherClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest("Owner Only", open.Version));
            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var duplicateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest("  done  ", open.Version));
            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var missingNameResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest("   ", open.Version));
            missingNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var tooLongNameResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest(new string('A', 26), open.Version));
            tooLongNameResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var updateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest("  In Review  ", open.Version));
            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.Statuses
                .AsNoTracking()
                .SingleAsync(status => status.Id == open.Id);

            persisted.Name.Should().Be("In Review");
            persisted.NormalizedName.Should().Be("IN REVIEW");
            done.Name.Should().Be("Done");
        }

        [Fact]
        public async Task UpdateStatusEndpoint_ShouldHandleConcurrencyConflicts()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var staleVersion = open.Version + 1;
            var updateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}",
                new UpdateStatusRequest("In Review", staleVersion));

            updateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.Statuses
                .AsNoTracking()
                .SingleAsync(status => status.Id == open.Id);

            persisted.Name.Should().Be("Open");
        }

        [Fact]
        public async Task DeleteStatusEndpoint_ShouldDeleteUnusedStatus_ForOwnerOnly()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var otherClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var otherUser = await RegisterAsync(otherClient);
            Authenticate(otherClient, otherUser.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var ownerOnlyResponse = await otherClient.DeleteAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}?version={open.Version}");
            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            uint deleteVersion;
            await using (var db = CreateKanbanDbContext())
            {
                var persistedStatus = await db.Statuses.SingleAsync(status => status.Id == open.Id);
                persistedStatus.SetActiveState(false);
                await db.SaveChangesAsync();
                deleteVersion = persistedStatus.Version;
            }

            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}?version={deleteVersion}");
            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using var verifyDb = CreateKanbanDbContext();
            var statusStillExists = await verifyDb.Statuses
                .AsNoTracking()
                .AnyAsync(status => status.Id == open.Id);

            statusStillExists.Should().BeFalse();
        }

        [Fact]
        public async Task DeleteStatusEndpoint_ShouldFail_WhenStatusIsUsedByTask()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            await using (var db = CreateKanbanDbContext())
            {
                var persistedStatus = await db.Statuses.SingleAsync(status => status.Id == open.Id);
                persistedStatus.SetActiveState(false);
                var column = new Column(board.Id, "Backlog", 1);
                var task = new TaskItem(
                    board.Id,
                    column.Id,
                    open.Id,
                    "Keep this status",
                    1,
                    DateTime.UtcNow.AddDays(1));

                await db.Columns.AddAsync(column);
                await db.TaskItems.AddAsync(task);
                await db.SaveChangesAsync();
            }

            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}?version={open.Version}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var statusStillExists = await verifyDb.Statuses
                .AsNoTracking()
                .AnyAsync(status => status.Id == open.Id);

            statusStillExists.Should().BeTrue();
        }

        [Fact]
        public async Task DeleteStatusEndpoint_ShouldHandleConcurrencyConflicts()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for statuses", null, null));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            uint currentVersion;
            await using (var db = CreateKanbanDbContext())
            {
                var persistedStatus = await db.Statuses.SingleAsync(status => status.Id == open.Id);
                persistedStatus.SetActiveState(false);
                await db.SaveChangesAsync();
                currentVersion = persistedStatus.Version;
            }
            var staleVersion = currentVersion + 1;
            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/statuses/{open.Id}?version={staleVersion}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var statusStillExists = await verifyDb.Statuses
                .AsNoTracking()
                .AnyAsync(status => status.Id == open.Id);

            statusStillExists.Should().BeTrue();
        }
    }
}
