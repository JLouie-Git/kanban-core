using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Columns.ActiveState;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardColumnsEndpointsTests : ApiEndpointTestBase
    {
        public BoardColumnsEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task UpdateColumnActiveStateEndpoint_ShouldRequireOwnerAuthorization()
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
                new CreateProjectRequest("Project", "Column lifecycle authorization"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            (await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(inactiveMember.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ownerClient.DeleteAsync(
                $"/api/projects/{project.Id}/members/{inactiveMember.UserId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

            var endpoint = $"/api/boards/{board.Id}/columns/{column.Id}/active-state";
            var request = new UpdateColumnActiveStateRequest(false, column.Version);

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
        public async Task UpdateColumnActiveStateEndpoint_ShouldEnforceLifecycleAndConcurrencyRules()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);
            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Column lifecycle rules"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
            var endpoint = $"/api/boards/{board.Id}/columns/{column.Id}/active-state";

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateColumnActiveStateRequest(true, column.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateColumnActiveStateRequest(false, column.Version + 1))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateColumnActiveStateRequest(false, column.Version))).StatusCode
                .Should().Be(HttpStatusCode.NoContent);

            uint inactiveColumnVersion;
            await using (var db = CreateKanbanDbContext())
            {
                inactiveColumnVersion = await db.Columns
                    .Where(existingColumn => existingColumn.Id == column.Id)
                    .Select(existingColumn => existingColumn.Version)
                    .SingleAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateColumnActiveStateRequest(false, inactiveColumnVersion))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(existingColumn => existingColumn.Id == column.Id);
                persistedColumn.SetActiveState(true);
                var persistedBoard = await db.Boards.SingleAsync(existingBoard => existingBoard.Id == board.Id);
                persistedBoard.Deactivate();
                await db.SaveChangesAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateColumnActiveStateRequest(false, inactiveColumnVersion))).StatusCode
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
                new UpdateColumnActiveStateRequest(false, inactiveColumnVersion))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task CreateColumnEndpoint_ShouldCreateColumnsValidateRulesAndHandleConcurrency()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var boardDetails = await GetJsonAsync<GetBoardDetailsResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards/{board.Id}");

            var firstColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            firstColumn.Name.Should().Be("Backlog");
            firstColumn.Order.Should().Be(1);

            boardDetails = await GetJsonAsync<GetBoardDetailsResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards/{board.Id}");

            var secondColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Done"));

            secondColumn.Order.Should().Be(2);

            var duplicateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("  backlog  "));

            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var ownerOnlyResponse = await otherClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Owner Only"));

            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var successResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("In Progress"));

            successResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public async Task GetColumnsEndpoint_ShouldReturnColumnsInOrder_ForOwnerAndActiveMembersOnly()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var activeMemberClient = CreateClient(factory);
            using var inactiveMemberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var activeMember = await RegisterAsync(activeMemberClient);
            Authenticate(activeMemberClient, activeMember.Token);

            var inactiveMember = await RegisterAsync(inactiveMemberClient);
            Authenticate(inactiveMemberClient, inactiveMember.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var addActiveMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(activeMember.UserId));
            addActiveMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var addInactiveMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(inactiveMember.UserId));
            addInactiveMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var removeInactiveMember = await ownerClient.DeleteAsync(
                $"/api/projects/{project.Id}/members/{inactiveMember.UserId}");
            removeInactiveMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Zeta"));
            await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Alpha"));
            await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Middle"));

            var ownerColumns = await GetJsonAsync<List<GetColumnListItemResponse>>(
                ownerClient,
                $"/api/boards/{board.Id}/columns");

            ownerColumns.Select(x => x.Name).Should().Equal("Zeta", "Alpha", "Middle");
            ownerColumns.Select(x => x.Order).Should().Equal(1, 2, 3);

            var activeMemberColumns = await GetJsonAsync<List<GetColumnListItemResponse>>(
                activeMemberClient,
                $"/api/boards/{board.Id}/columns");

            activeMemberColumns.Select(x => x.Name).Should().Equal("Zeta", "Alpha", "Middle");

            var inactiveMemberResponse = await inactiveMemberClient.GetAsync($"/api/boards/{board.Id}/columns");
            inactiveMemberResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var outsiderResponse = await outsiderClient.GetAsync($"/api/boards/{board.Id}/columns");
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Fact]
        public async Task CreateColumnEndpoint_ShouldAllocateDistinctOrders_ForConcurrentCreates()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var createFirst = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
            var createSecond = ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Done"));

            var responses = await Task.WhenAll(createFirst, createSecond);

            responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.OK);

            var payloads = await Task.WhenAll(
                responses[0].Content.ReadFromJsonAsync<CreateColumnResponse>(JsonOptions),
                responses[1].Content.ReadFromJsonAsync<CreateColumnResponse>(JsonOptions));

            payloads.Should().OnlyContain(payload => payload != null);
            payloads.Select(payload => payload!.Order).Should().BeEquivalentTo(new[] { 1, 2 });

            await using var verifyDb = CreateKanbanDbContext();
            var persistedOrders = await verifyDb.Columns
                .AsNoTracking()
                .Where(column => column.BoardId == board.Id)
                .OrderBy(column => column.Order)
                .Select(column => column.Order)
                .ToListAsync();

            persistedOrders.Should().Equal(1, 2);
        }

        [Fact]
        public async Task CreateColumnEndpoint_ShouldAllocateFromMaxExistingOrder_WhenBoardHasSparseOrders()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var firstColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
            var secondColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Done"));

            await using (var db = CreateKanbanDbContext())
            {
                var doneColumn = await db.Columns.SingleAsync(column => column.Id == secondColumn.Id);
                doneColumn.SetOrder(3);
                await db.SaveChangesAsync();
            }

            var appendedColumn = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("In Progress"));

            appendedColumn.Order.Should().Be(4);

            await using var verifyDb = CreateKanbanDbContext();
            var persistedOrders = await verifyDb.Columns
                .AsNoTracking()
                .Where(column => column.BoardId == board.Id)
                .OrderBy(column => column.Order)
                .Select(column => column.Order)
                .ToListAsync();

            persistedOrders.Should().Equal(1, 3, 4);
        }

        [Fact]
        public async Task DeleteColumnEndpoint_ShouldDeleteEmptyColumnAndCompactOrders_ForOwnerOnly()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var otherClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var other = await RegisterAsync(otherClient);
            Authenticate(otherClient, other.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
            var doing = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Doing"));
            var done = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Done"));

            var ownerOnlyResponse = await otherClient.DeleteAsync(
                $"/api/boards/{board.Id}/columns/{doing.Id}?version={doing.Version}");
            ownerOnlyResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            uint deleteVersion;
            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(column => column.Id == doing.Id);
                persistedColumn.SetActiveState(false);
                await db.SaveChangesAsync();
                deleteVersion = persistedColumn.Version;
            }

            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/columns/{doing.Id}?version={deleteVersion}");
            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using var verifyDb = CreateKanbanDbContext();
            var persistedColumns = await verifyDb.Columns
                .AsNoTracking()
                .Where(column => column.BoardId == board.Id)
                .OrderBy(column => column.Order)
                .Select(column => new { column.Id, column.Order })
                .ToListAsync();

            persistedColumns.Select(column => column.Id).Should().Equal(backlog.Id, done.Id);
            persistedColumns.Select(column => column.Order).Should().Equal(1, 2);
        }

        [Fact]
        public async Task DeleteColumnEndpoint_ShouldFail_WhenColumnContainsTasks()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(existingColumn => existingColumn.Id == column.Id);
                persistedColumn.SetActiveState(false);
                var status = new Status(board.Id, "Open");
                var task = new TaskItem(
                    board.Id,
                    column.Id,
                    status.Id,
                    "Keep this column",
                    1,
                    DateTime.UtcNow.AddDays(1));

                await db.Statuses.AddAsync(status);
                await db.TaskItems.AddAsync(task);
                await db.SaveChangesAsync();
            }

            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/columns/{column.Id}?version={column.Version}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var columnStillExists = await verifyDb.Columns
                .AsNoTracking()
                .AnyAsync(existingColumn => existingColumn.Id == column.Id);

            columnStillExists.Should().BeTrue();
        }

        [Fact]
        public async Task DeleteColumnEndpoint_ShouldHandleConcurrencyConflicts()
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
                new CreateBoardRequest("Workflow Board", "Board for columns", null, null));

            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            uint currentVersion;
            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(existingColumn => existingColumn.Id == column.Id);
                persistedColumn.SetActiveState(false);
                await db.SaveChangesAsync();
                currentVersion = persistedColumn.Version;
            }
            var staleVersion = currentVersion + 1;
            var deleteResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/columns/{column.Id}?version={staleVersion}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var columnStillExists = await verifyDb.Columns
                .AsNoTracking()
                .AnyAsync(existingColumn => existingColumn.Id == column.Id);

            columnStillExists.Should().BeTrue();
        }
    }
}
