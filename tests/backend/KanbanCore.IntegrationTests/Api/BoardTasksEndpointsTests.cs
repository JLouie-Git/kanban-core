using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class BoardTasksEndpointsTests : ApiEndpointTestBase
    {
        public BoardTasksEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Fact]
        public async Task UpdateTaskActiveStateEndpoint_ShouldAuthorizeOwnerAndActiveMembersOnly()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var anonymousClient = CreateClient(factory);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var inactiveMemberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);
            using var adminClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);
            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);
            var inactiveMember = await RegisterAsync(inactiveMemberClient);
            Authenticate(inactiveMemberClient, inactiveMember.Token);
            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);
            var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
            Authenticate(adminClient, admin.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Task lifecycle authorization"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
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

            var task = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(
                    column.Id,
                    "Task",
                    null,
                    null,
                    1,
                    status.Id,
                    DateTime.UtcNow.Date.AddDays(1)));
            var endpoint = $"/api/boards/{board.Id}/tasks/{task.Id}/active-state";
            var deactivateRequest = new UpdateTaskActiveStateRequest(false, task.Version);

            (await anonymousClient.PatchAsJsonAsync(endpoint, deactivateRequest)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized);
            (await inactiveMemberClient.PatchAsJsonAsync(endpoint, deactivateRequest)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await outsiderClient.PatchAsJsonAsync(endpoint, deactivateRequest)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await adminClient.PatchAsJsonAsync(endpoint, deactivateRequest)).StatusCode
                .Should().Be(HttpStatusCode.NotFound);
            (await memberClient.PatchAsJsonAsync(endpoint, deactivateRequest)).StatusCode
                .Should().Be(HttpStatusCode.NoContent);

            var deactivatedTask = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{task.Id}");
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(true, deactivatedTask.Version))).StatusCode
                .Should().Be(HttpStatusCode.NoContent);
        }

        [Fact]
        public async Task UpdateTaskActiveStateEndpoint_ShouldEnforceLifecycleConcurrencyAndParentRules()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);
            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Task lifecycle rules"));
            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", null, null, null));
            var column = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));
            var status = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));
            var task = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(
                    column.Id,
                    "Task",
                    null,
                    null,
                    1,
                    status.Id,
                    DateTime.UtcNow.Date.AddDays(1)));
            var endpoint = $"/api/boards/{board.Id}/tasks/{task.Id}/active-state";

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(true, task.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(false, task.Version + 1))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(false, task.Version))).StatusCode
                .Should().Be(HttpStatusCode.NoContent);

            var inactiveTask = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{task.Id}");

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(false, inactiveTask.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(existingColumn => existingColumn.Id == column.Id);
                persistedColumn.SetActiveState(false);
                await db.SaveChangesAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(true, inactiveTask.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedColumn = await db.Columns.SingleAsync(existingColumn => existingColumn.Id == column.Id);
                persistedColumn.SetActiveState(true);
                var persistedStatus = await db.Statuses.SingleAsync(existingStatus => existingStatus.Id == status.Id);
                persistedStatus.SetActiveState(false);
                await db.SaveChangesAsync();
            }

            (await ownerClient.PatchAsJsonAsync(
                endpoint,
                new UpdateTaskActiveStateRequest(true, inactiveTask.Version))).StatusCode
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
                new UpdateTaskActiveStateRequest(true, inactiveTask.Version))).StatusCode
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
                new UpdateTaskActiveStateRequest(true, inactiveTask.Version))).StatusCode
                .Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task CreateTaskEndpoint_ShouldCreateValidatePersistAndAuthorize()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);
            using var adminClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var admin = await LoginAsync(adminClient, "Administrator", "Admin:12345!");
            Authenticate(adminClient, admin.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(9).AddMinutes(30);
            var created = await PostJsonAsync<CreateTaskResponse>(
                memberClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "  First Task  ", "  Description  ", owner.UserId, 1, open.Id, dueDate));

            created.BoardId.Should().Be(board.Id);
            created.ColumnId.Should().Be(backlog.Id);
            created.StatusId.Should().Be(open.Id);
            created.Title.Should().Be("First Task");
            created.Description.Should().Be("Description");
            created.AssigneeUserId.Should().Be(owner.UserId);
            created.AssigneeDisplayName.Should().BeNull();
            created.AssigneeUserName.Should().Be(owner.Username);
            created.Order.Should().Be(1);
            created.DueDate.Kind.Should().Be(DateTimeKind.Utc);
            created.DueDate.Should().Be(dueDate);
            created.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
            created.UpdatedAt.Kind.Should().Be(DateTimeKind.Utc);

            var duplicateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "first task", null, null, 2, open.Id, dueDate));
            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var invalidAssigneeResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Invalid Assignee", null, outsider.UserId, 2, open.Id, dueDate));
            invalidAssigneeResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var missingTitleResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "   ", null, null, 2, open.Id, dueDate));
            missingTitleResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var tooLongTitleResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, new string('A', 51), null, null, 2, open.Id, dueDate));
            tooLongTitleResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var invalidOrderResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Invalid Order", null, null, 0, open.Id, dueDate));
            invalidOrderResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var missingDueDateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Missing Due", null, null, 2, open.Id, null));
            missingDueDateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var pastDueDateResponse = await ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Past Due", null, null, 2, open.Id, DateTime.UtcNow.Date.AddDays(-1)));
            pastDueDateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var invalidDueDateFormatResponse = await ownerClient.PostAsync(
                $"/api/boards/{board.Id}/tasks",
                new StringContent(
                    $$"""
                    {
                      "columnId": "{{backlog.Id}}",
                      "title": "Invalid Due Format",
                      "description": null,
                      "assigneeUserId": null,
                      "order": 2,
                      "statusId": "{{open.Id}}",
                      "dueDate": "not-a-date"
                    }
                    """,
                    Encoding.UTF8,
                    "application/json"));
            invalidDueDateFormatResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var invalidDueDateFormatProblem = await invalidDueDateFormatResponse.Content
                .ReadFromJsonAsync<ValidationProblemDetails>(JsonOptions);
            invalidDueDateFormatProblem.Should().NotBeNull();
            invalidDueDateFormatProblem!.Errors.Should()
                .ContainKey("dueDate")
                .WhoseValue.Should().Contain("Invalid data format.");
            invalidDueDateFormatProblem.Errors.Should().NotContainKey("request");

            var outsiderResponse = await outsiderClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Outsider", null, null, 2, open.Id, dueDate));
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var unrelatedAdminResponse = await adminClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Unrelated Admin", null, null, 2, open.Id, dueDate));
            unrelatedAdminResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.TaskItems
                .AsNoTracking()
                .SingleAsync(task => task.Id == created.Id);

            persisted.Title.Should().Be("First Task");
            persisted.Description.Should().Be("Description");
            persisted.NormalizedTitle.Should().Be("FIRST TASK");
            persisted.DueDate.Kind.Should().Be(DateTimeKind.Utc);
            persisted.DueDate.Should().Be(dueDate);
            persisted.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
            persisted.UpdatedAt.Kind.Should().Be(DateTimeKind.Utc);
        }

        [Fact]
        public async Task CreateTaskEndpoint_ShouldInsertAtRequestedOrder_AndKeepColumnOrdersContiguous()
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
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1);

            await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "First", null, null, 1, open.Id, dueDate));

            await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Second", null, null, 99, open.Id, dueDate));

            var inserted = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Inserted", null, null, 2, open.Id, dueDate));

            inserted.Order.Should().Be(2);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.TaskItems
                .AsNoTracking()
                .Where(task => task.ColumnId == backlog.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();

            persisted.Select(task => task.Title).Should().Equal("First", "Inserted", "Second");
            persisted.Select(task => task.Order).Should().Equal(1, 2, 3);
        }

        [Fact]
        public async Task GetTasksEndpoint_ShouldReturnTasksInOrderAndAuthorizeOwnerAndActiveMembers()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var anonymousClient = CreateClient(factory);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var doing = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Doing"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(9).AddMinutes(30);
            var first = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "First", "First description", member.UserId, 1, open.Id, dueDate));

            var third = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Third", null, null, 99, open.Id, dueDate.AddDays(2)));

            var second = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Second", null, null, 2, open.Id, dueDate.AddDays(1)));

            await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(doing.Id, "Other Column", null, null, 1, open.Id, dueDate));

            var anonymousResponse = await anonymousClient.GetAsync($"/api/boards/{board.Id}/tasks?columnId={backlog.Id}");
            anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var ownerTasks = await GetJsonAsync<List<GetTaskListItemResponse>>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks?columnId={backlog.Id}");

            ownerTasks.Select(task => task.Id).Should().Equal(first.Id, second.Id, third.Id);
            ownerTasks.Select(task => task.Order).Should().Equal(1, 2, 3);
            ownerTasks.Should().AllSatisfy(task =>
            {
                task.BoardId.Should().Be(board.Id);
                task.ColumnId.Should().Be(backlog.Id);
                task.StatusId.Should().Be(open.Id);
            });
            ownerTasks[0].Title.Should().Be("First");
            ownerTasks[0].AssigneeUserId.Should().Be(member.UserId);
            ownerTasks[0].AssigneeDisplayName.Should().BeNull();
            ownerTasks[0].AssigneeUserName.Should().Be(member.Username);
            ownerTasks[0].DueDate.Should().Be(dueDate);
            ownerTasks[0].Version.Should().Be(first.Version);

            var memberTasks = await GetJsonAsync<List<GetTaskListItemResponse>>(
                memberClient,
                $"/api/boards/{board.Id}/tasks?columnId={backlog.Id}");
            memberTasks.Select(task => task.Id).Should().Equal(first.Id, second.Id, third.Id);

            var outsiderResponse = await outsiderClient.GetAsync($"/api/boards/{board.Id}/tasks?columnId={backlog.Id}");
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var inactiveMember = await ownerClient.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
            inactiveMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var inactiveMemberResponse = await memberClient.GetAsync($"/api/boards/{board.Id}/tasks?columnId={backlog.Id}");
            inactiveMemberResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var missingColumnResponse = await ownerClient.GetAsync($"/api/boards/{board.Id}/tasks?columnId={Guid.NewGuid()}");
            missingColumnResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var moveFromListVersionResponse = await ownerClient.PatchAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{first.Id}/position",
                new UpdateTaskPositionRequest(doing.Id, 2, ownerTasks[0].Version));
            moveFromListVersionResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var staleMoveResponse = await ownerClient.PatchAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{first.Id}/position",
                new UpdateTaskPositionRequest(backlog.Id, 1, ownerTasks[0].Version));
            staleMoveResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var movedTask = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{first.Id}");
            movedTask.ColumnId.Should().Be(doing.Id);
        }

        [Fact]
        public async Task GetTaskDetailsEndpoint_ShouldReturnTaskDetailsAndAuthorizeOwnerAndActiveMembers()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var anonymousClient = CreateClient(factory);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var doing = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Doing"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(9).AddMinutes(30);
            var created = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "First Task", "Description", member.UserId, 1, open.Id, dueDate));

            var anonymousResponse = await anonymousClient.GetAsync($"/api/boards/{board.Id}/tasks/{created.Id}");
            anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var ownerDetails = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{created.Id}");

            ownerDetails.Id.Should().Be(created.Id);
            ownerDetails.BoardId.Should().Be(board.Id);
            ownerDetails.ColumnId.Should().Be(backlog.Id);
            ownerDetails.StatusId.Should().Be(open.Id);
            ownerDetails.Title.Should().Be("First Task");
            ownerDetails.Description.Should().Be("Description");
            ownerDetails.AssigneeUserId.Should().Be(member.UserId);
            ownerDetails.AssigneeDisplayName.Should().BeNull();
            ownerDetails.AssigneeUserName.Should().Be(member.Username);
            ownerDetails.Order.Should().Be(1);
            ownerDetails.DueDate.Should().Be(dueDate);
            ownerDetails.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
            ownerDetails.UpdatedAt.Kind.Should().Be(DateTimeKind.Utc);
            ownerDetails.Version.Should().Be(created.Version);

            var memberDetails = await GetJsonAsync<GetTaskDetailsResponse>(
                memberClient,
                $"/api/boards/{board.Id}/tasks/{created.Id}");
            memberDetails.Id.Should().Be(created.Id);

            var outsiderResponse = await outsiderClient.GetAsync($"/api/boards/{board.Id}/tasks/{created.Id}");
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var inactiveMember = await ownerClient.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
            inactiveMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var inactiveMemberResponse = await memberClient.GetAsync($"/api/boards/{board.Id}/tasks/{created.Id}");
            inactiveMemberResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var wrongBoardResponse = await ownerClient.GetAsync($"/api/boards/{Guid.NewGuid()}/tasks/{created.Id}");
            wrongBoardResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var missingTaskResponse = await ownerClient.GetAsync($"/api/boards/{board.Id}/tasks/{Guid.NewGuid()}");
            missingTaskResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Fact]
        public async Task UpdateTaskEndpoint_ShouldUpdateValidateAuthorizeAndHandleConflicts()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var doing = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Doing"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var ready = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Ready"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(9).AddMinutes(30);
            var created = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "First Task", "Description", owner.UserId, 1, open.Id, dueDate));

            await Task.Delay(5);

            var updateDueDate = DateTime.UtcNow.Date.AddDays(2).AddHours(10).AddMinutes(45);
            var updateResponse = await memberClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("  Updated Task  ", "  Updated description  ", member.UserId, ready.Id, updateDueDate, created.Version));

            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var updatedDetails = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{created.Id}");

            updatedDetails.Title.Should().Be("Updated Task");
            updatedDetails.Description.Should().Be("Updated description");
            updatedDetails.AssigneeUserId.Should().Be(member.UserId);
            updatedDetails.StatusId.Should().Be(ready.Id);
            updatedDetails.DueDate.Kind.Should().Be(DateTimeKind.Utc);
            updatedDetails.DueDate.Should().Be(updateDueDate);
            updatedDetails.UpdatedAt.Should().BeAfter(created.UpdatedAt);

            var duplicate = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Other Task", null, null, 2, open.Id, dueDate));

            var duplicateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest(" other task ", null, null, ready.Id, updateDueDate, updatedDetails.Version));
            duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var missingTitleResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("   ", null, null, ready.Id, updateDueDate, updatedDetails.Version));
            missingTitleResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var tooLongTitleResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest(new string('A', 51), null, null, ready.Id, updateDueDate, updatedDetails.Version));
            tooLongTitleResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var missingDueDateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Missing Due", null, null, ready.Id, null, updatedDetails.Version));
            missingDueDateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var pastDueDateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Past Due", null, null, ready.Id, DateTime.UtcNow.Date.AddDays(-1), updatedDetails.Version));
            pastDueDateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var invalidDueDateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Invalid Due", null, null, ready.Id, DateTime.SpecifyKind(updateDueDate, DateTimeKind.Unspecified), updatedDetails.Version));
            invalidDueDateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var invalidDueDateFormatResponse = await ownerClient.PutAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new StringContent(
                    $$"""
                    {
                      "title": "Invalid Due Format",
                      "description": null,
                      "assigneeUserId": null,
                      "statusId": "{{ready.Id}}",
                      "dueDate": "not-a-date",
                      "version": {{updatedDetails.Version}}
                    }
                    """,
                    Encoding.UTF8,
                    "application/json"));
            invalidDueDateFormatResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var invalidDueDateFormatProblem = await invalidDueDateFormatResponse.Content
                .ReadFromJsonAsync<ValidationProblemDetails>(JsonOptions);
            invalidDueDateFormatProblem.Should().NotBeNull();
            invalidDueDateFormatProblem!.Errors.Should()
                .ContainKey("dueDate")
                .WhoseValue.Should().Contain("Invalid data format.");
            invalidDueDateFormatProblem.Errors.Should().NotContainKey("request");

            var invalidAssigneeResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Invalid Assignee", null, outsider.UserId, ready.Id, updateDueDate, updatedDetails.Version));
            invalidAssigneeResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var outsiderResponse = await outsiderClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Outsider", null, null, ready.Id, updateDueDate, updatedDetails.Version));
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var wrongBoardResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{Guid.NewGuid()}/tasks/{created.Id}",
                new UpdateTaskRequest("Wrong Board", null, null, ready.Id, updateDueDate, updatedDetails.Version));
            wrongBoardResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var staleVersionResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Stale", null, null, ready.Id, updateDueDate, updatedDetails.Version + 1));
            staleVersionResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await using var verifyDb = CreateKanbanDbContext();
            var persisted = await verifyDb.TaskItems
                .AsNoTracking()
                .SingleAsync(task => task.Id == created.Id);

            persisted.Title.Should().Be("Updated Task");
            persisted.Description.Should().Be("Updated description");
            persisted.AssigneeUserId.Should().Be(member.UserId);
            persisted.StatusId.Should().Be(ready.Id);
            persisted.NormalizedTitle.Should().Be("UPDATED TASK");
            persisted.DueDate.Kind.Should().Be(DateTimeKind.Utc);
            persisted.DueDate.Should().Be(updateDueDate);
            persisted.UpdatedAt.Should().BeAfter(created.UpdatedAt);

            duplicate.Id.Should().NotBeEmpty();
        }

        [Fact]
        public async Task UpdateTaskEndpoint_ShouldPreserveUnchangedInactiveAssignee()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1);
            var created = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Assigned Task", null, member.UserId, 1, open.Id, dueDate));

            var deactivateMember = await ownerClient.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
            deactivateMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var updateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{created.Id}",
                new UpdateTaskRequest("Updated Assigned Task", null, member.UserId, open.Id, dueDate, created.Version));
            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var updatedDetails = await GetJsonAsync<GetTaskDetailsResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks/{created.Id}");

            updatedDetails.Title.Should().Be("Updated Assigned Task");
            updatedDetails.AssigneeUserId.Should().Be(member.UserId);
        }

        [Fact]
        public async Task DeleteTaskEndpoint_ShouldDeleteCompactOrdersAuthorizeAndHandleConcurrency()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var ownerClient = CreateClient(factory);
            using var memberClient = CreateClient(factory);
            using var outsiderClient = CreateClient(factory);

            var owner = await RegisterAsync(ownerClient);
            Authenticate(ownerClient, owner.Token);

            var member = await RegisterAsync(memberClient);
            Authenticate(memberClient, member.Token);

            var outsider = await RegisterAsync(outsiderClient);
            Authenticate(outsiderClient, outsider.Token);

            var project = await PostJsonAsync<CreateProjectResponse>(
                ownerClient,
                "/api/projects",
                new CreateProjectRequest("Project", "Integration project"));

            var board = await PostJsonAsync<CreateBoardResponse>(
                ownerClient,
                $"/api/projects/{project.Id}/boards",
                new CreateBoardRequest("Workflow Board", "Board for tasks", null, null));

            var addMember = await ownerClient.PostAsJsonAsync(
                $"/api/projects/{project.Id}/members",
                new AddProjectMemberRequest(member.UserId));
            addMember.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var backlog = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Backlog"));

            var doing = await PostJsonAsync<CreateColumnResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/columns",
                new CreateColumnRequest("Doing"));

            var open = await PostJsonAsync<CreateStatusResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/statuses",
                new CreateStatusRequest("Open"));

            var dueDate = DateTime.UtcNow.Date.AddDays(1).AddHours(9).AddMinutes(30);
            var first = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "First", null, null, 1, open.Id, dueDate));

            var deleted = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Deleted", null, null, 2, open.Id, dueDate.AddDays(1)));

            var third = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Third", null, null, 3, open.Id, dueDate.AddDays(2)));

            await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(doing.Id, "Other Column", null, null, 1, open.Id, dueDate));

            var outsiderResponse = await outsiderClient.DeleteAsync(
                $"/api/boards/{board.Id}/tasks/{deleted.Id}?version={deleted.Version}");
            outsiderResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            uint deleteVersion;
            await using (var db = CreateKanbanDbContext())
            {
                var persistedTask = await db.TaskItems.SingleAsync(task => task.Id == deleted.Id);
                persistedTask.SetActiveState(false);
                await db.SaveChangesAsync();
                deleteVersion = persistedTask.Version;
            }

            var deleteResponse = await memberClient.DeleteAsync(
                $"/api/boards/{board.Id}/tasks/{deleted.Id}?version={deleteVersion}");
            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var missingDeletedTaskResponse = await ownerClient.GetAsync(
                $"/api/boards/{board.Id}/tasks/{deleted.Id}");
            missingDeletedTaskResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var missingVersionResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/tasks/{third.Id}");
            missingVersionResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var staleCandidate = await PostJsonAsync<CreateTaskResponse>(
                ownerClient,
                $"/api/boards/{board.Id}/tasks",
                new CreateTaskRequest(backlog.Id, "Stale Candidate", null, null, 3, open.Id, dueDate.AddDays(3)));

            var updateResponse = await ownerClient.PutAsJsonAsync(
                $"/api/boards/{board.Id}/tasks/{staleCandidate.Id}",
                new UpdateTaskRequest("Updated Stale Candidate", null, null, open.Id, dueDate.AddDays(4), staleCandidate.Version));
            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            await using (var db = CreateKanbanDbContext())
            {
                var persistedTask = await db.TaskItems.SingleAsync(task => task.Id == staleCandidate.Id);
                persistedTask.SetActiveState(false);
                await db.SaveChangesAsync();
            }

            var staleVersionResponse = await ownerClient.DeleteAsync(
                $"/api/boards/{board.Id}/tasks/{staleCandidate.Id}?version={staleCandidate.Version}");
            staleVersionResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // A fresh version cannot bypass the meaningful edit's retained history.
            await using (var db = CreateKanbanDbContext())
            {
                var currentVersion = await db.TaskItems.Where(task => task.Id == staleCandidate.Id)
                    .Select(task => task.Version).SingleAsync();
                var significantHistoryResponse = await ownerClient.DeleteAsync(
                    $"/api/boards/{board.Id}/tasks/{staleCandidate.Id}?version={currentVersion}");
                significantHistoryResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
                (await significantHistoryResponse.Content.ReadAsStringAsync())
                    .Should().Contain("Tasks with significant activity history cannot be permanently deleted.");
            }

            await using var verifyDb = CreateKanbanDbContext();
            var deletedExists = await verifyDb.TaskItems
                .AsNoTracking()
                .AnyAsync(task => task.Id == deleted.Id);
            deletedExists.Should().BeFalse();

            var backlogTasks = await verifyDb.TaskItems
                .AsNoTracking()
                .Where(task => task.ColumnId == backlog.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Id, task.Title, task.Order })
                .ToListAsync();

            backlogTasks.Select(task => task.Id).Should().Equal(first.Id, third.Id, staleCandidate.Id);
            backlogTasks.Select(task => task.Order).Should().Equal(1, 2, 3);

            var otherColumnOrders = await verifyDb.TaskItems
                .AsNoTracking()
                .Where(task => task.ColumnId == doing.Id)
                .OrderBy(task => task.Order)
                .Select(task => task.Order)
                .ToListAsync();
            otherColumnOrders.Should().Equal(1);
        }
    }
}
