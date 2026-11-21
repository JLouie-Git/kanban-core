using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.TaskComments;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Get;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KanbanCore.IntegrationTests.Api;

public sealed class TaskCommentsEndpointsTests : ApiEndpointTestBase
{
    public TaskCommentsEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommentActivity_RecordsOnlyMeaningfulCommittedOperationsWithoutContent(bool isReply)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);
        using var outsider = CreateClient(factory);
        Authenticate(outsider, (await RegisterAsync(outsider)).Token);
        var workspace = await CreateWorkspaceAsync(client);
        TaskCommentResponse? parent = null;
        if (isReply)
            parent = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Private parent"));

        var comment = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint,
            new CreateTaskCommentRequest("Private original", parent?.Id));
        var endpoint = $"{workspace.Endpoint}/{comment.Id}";
        var events = new List<ActivityEventType> {
            isReply ? ActivityEventType.TaskReplyCreated : ActivityEventType.TaskCommentCreated
        };
        await AssertHistoryAsync();

        // Normalized no-ops keep existing revision/version behavior but add no activity.
        (await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("  Private original  ", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var current = await GetJsonAsync<TaskCommentContentResponse>(client, endpoint);
        await AssertHistoryAsync();
        (await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Private edited", current.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var edited = await GetJsonAsync<TaskCommentContentResponse>(client, endpoint);
        events.Add(isReply ? ActivityEventType.TaskReplyUpdated : ActivityEventType.TaskCommentUpdated);
        await AssertHistoryAsync();

        (await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Stale", current.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.DeleteAsync($"{endpoint}?version={current.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest(" ", edited.Version)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await outsider.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Unauthorized", edited.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Invalid parent", Guid.NewGuid())))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertHistoryAsync();

        var reply = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint,
            new CreateTaskCommentRequest("Private reply", comment.Id));
        // Replying to a reply keeps the existing flattened root comment context.
        await using (var db = CreateKanbanDbContext()) {
            var replyActivity = await db.Activities.SingleAsync(activity => activity.EntityId == reply.Id.ToString());
            replyActivity.ParentCommentId.Should().Be(parent?.Id ?? comment.Id);
        }
        var protectedComment = parent ?? comment;
        var protectedVersion = isReply ? protectedComment.Version : edited.Version;
        (await client.DeleteAsync($"{workspace.Endpoint}/{protectedComment.Id}?version={protectedVersion}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        await AssertHistoryAsync();
        (await client.DeleteAsync($"{workspace.Endpoint}/{reply.Id}?version={reply.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.DeleteAsync($"{endpoint}?version={edited.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        events.Add(isReply ? ActivityEventType.TaskReplyDeleted : ActivityEventType.TaskCommentDeleted);
        await AssertHistoryAsync();
        (await client.DeleteAsync($"{endpoint}?version={edited.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Deleted", edited.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertHistoryAsync();

        if (parent is not null) {
            (await client.DeleteAsync($"{workspace.Endpoint}/{parent.Id}?version={parent.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            await AssertHistoryAsync();
        }

        async Task AssertHistoryAsync()
        {
            await using var db = CreateKanbanDbContext();
            var history = await db.Activities.Where(activity => activity.EntityId == comment.Id.ToString())
                .OrderBy(activity => activity.OccurredAt).ToListAsync();
            history.Select(activity => activity.EventType).Should().Equal(events);
            foreach (var activity in history) {
                activity.ActorUserId.Should().Be(user.UserId);
                activity.Entity.Should().Be(new ActivityEntitySnapshot(comment.Id.ToString()));
                activity.ParentCommentId.Should().Be(parent?.Id);
                activity.FieldChanges.Should().BeEmpty();
                System.Text.Json.JsonSerializer.Serialize(activity).Should().NotContain("Private");
                activity.IsSignificantTaskActivity.Should().BeTrue();
                activity.EntityType.Should().Be(isReply ? ActivityEntityType.TaskReply : ActivityEntityType.TaskComment);
                activity.TaskId.Should().Be(workspace.TaskId);
                activity.BoardId.Should().Be(workspace.BoardId);
                activity.ProjectId.Should().Be(workspace.ProjectId);
                activity.Task!.Name.Should().Be("Task");
                activity.Board!.Name.Should().Be("Board");
                activity.Project!.Name.Should().Be((await db.Projects.SingleAsync(p => p.Id == workspace.ProjectId)).Name);
            }
        }
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("update", false)]
    [InlineData("delete", false)]
    [InlineData("create", true)]
    [InlineData("update", true)]
    [InlineData("delete", true)]
    public async Task CommentActivity_SaveFailureRollsBackCommentAndRevision(string operation, bool isReply)
    {
        var fault = new DuplicateCommentActivity();
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IActivityRecorder>(provider =>
                new DuplicateCommentActivityRecorder(new ActivityRecorder(
                    provider.GetRequiredService<IActivityRepository>(), provider.GetRequiredService<TimeProvider>()), fault)))));
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        Authenticate(client, (await RegisterAsync(client)).Token);
        var workspace = await CreateWorkspaceAsync(client);
        TaskCommentResponse? parent = null;
        if (isReply)
            parent = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Private parent"));
        var original = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Private original", parent?.Id));
        await using (var db = CreateKanbanDbContext())
            fault.ActivityId = (await db.Activities.SingleAsync(activity => activity.EntityId == original.Id.ToString())).Id;

        HttpResponseMessage response;
        if (operation == "create")
            response = await client.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Must roll back", parent?.Id));
        else if (operation == "update")
            response = await client.PutAsJsonAsync($"{workspace.Endpoint}/{original.Id}", new UpdateTaskCommentRequest("Must roll back", original.Version));
        else
            response = await client.DeleteAsync($"{workspace.Endpoint}/{original.Id}?version={original.Version}");
        using (response)
            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        await using var observer = CreateKanbanDbContext();
        (await observer.TaskComments.CountAsync()).Should().Be(isReply ? 2 : 1);
        var preserved = await observer.TaskComments.SingleAsync(comment => comment.Id == original.Id);
        preserved.Id.Should().Be(original.Id);
        preserved.Content.Should().Be(original.Content);
        preserved.Version.Should().Be(original.Version);
        preserved.ParentCommentId.Should().Be(parent?.Id);
        (await observer.TaskCommentRevisions.CountAsync()).Should().Be(0);
        (await observer.Activities.CountAsync(activity => activity.EntityType == ActivityEntityType.TaskComment)).Should().Be(1);
        (await observer.Activities.CountAsync(activity => activity.EntityType == ActivityEntityType.TaskReply)).Should().Be(isReply ? 1 : 0);
    }

    private sealed class DuplicateCommentActivity
    {
        public Guid? ActivityId { get; set; }
    }

    private sealed class DuplicateCommentActivityRecorder : IActivityRecorder
    {
        private readonly IActivityRecorder _inner;
        private readonly DuplicateCommentActivity _fault;

        public DuplicateCommentActivityRecorder(IActivityRecorder inner, DuplicateCommentActivity fault)
        {
            _inner = inner;
            _fault = fault;
        }

        public void Record(RecordActivityRequest request)
        {
            if (_fault.ActivityId.HasValue && request.EventType is ActivityEventType.TaskCommentCreated or
                ActivityEventType.TaskCommentUpdated or ActivityEventType.TaskCommentDeleted or
                ActivityEventType.TaskReplyCreated or ActivityEventType.TaskReplyUpdated or ActivityEventType.TaskReplyDeleted)
                request = request with { ActivityId = _fault.ActivityId };
            _inner.Record(request);
        }

        public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct)
            => _inner.IsRecordedAsync(activityId, ct);
    }

    [Fact]
    public async Task MismatchedBoardRoutes_CannotReadOrMutateCommentsOrHistory()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var siblingBoard = await PostJsonAsync<CreateBoardResponse>(owner,
            $"/api/projects/{workspace.ProjectId}/boards", new CreateBoardRequest("Sibling", null, null, null));
        var otherProject = await CreateWorkspaceAsync(owner);
        var comment = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Edited", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var current = await GetJsonAsync<TaskCommentContentResponse>(owner, $"{workspace.Endpoint}/{comment.Id}");

        foreach (var boardId in new[] { siblingBoard.Id, otherProject.BoardId })
        {
            var endpoint = $"/api/boards/{boardId}/tasks/{workspace.TaskId}/comments";
            foreach (var suffix in new[] { "", $"/{comment.Id}", $"/{comment.Id}/replies", $"/{comment.Id}/revisions" })
                (await owner.GetAsync($"{endpoint}{suffix}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.PostAsJsonAsync(endpoint, new CreateTaskCommentRequest("Injected")))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.PostAsJsonAsync(endpoint, new CreateTaskCommentRequest("Injected reply", comment.Id)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.PutAsJsonAsync($"{endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Override", current.Version)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.DeleteAsync($"{endpoint}/{comment.Id}?version={current.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        var preserved = (await GetCommentsAsync(owner, workspace.Endpoint)).Should().ContainSingle().Subject;
        preserved.Content.Should().Be("Edited");
        preserved.Version.Should().Be(current.Version);
        preserved.ReplyCount.Should().Be(0);
        (await GetJsonAsync<List<TaskCommentRevisionResponse>>(owner, $"{workspace.Endpoint}/{comment.Id}/revisions"))
            .Should().ContainSingle().Which.Content.Should().Be("Original");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TaskDeletion_ProtectsDiscussionsAndPreservesLifecycle(bool withReply)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        using var outsider = CreateClient(factory);
        Authenticate(outsider, (await RegisterAsync(outsider)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var endpoint = $"/api/boards/{workspace.BoardId}/tasks/{workspace.TaskId}";
        var task = await GetJsonAsync<GetTaskDetailsResponse>(owner, endpoint);

        // Active tasks remain protected even before a discussion exists.
        (await owner.DeleteAsync($"{endpoint}?version={task.Version}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Decision"));
        TaskCommentResponse? reply = null;
        if (withReply)
            reply = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Context", root.Id));
        (await owner.DeleteAsync($"{endpoint}?version={task.Version}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await owner.PatchAsJsonAsync($"{endpoint}/active-state", new UpdateTaskActiveStateRequest(false, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        task = await GetJsonAsync<GetTaskDetailsResponse>(owner, endpoint);
        (await outsider.DeleteAsync($"{endpoint}?version={task.Version}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var anonymous = CreateClient(factory);
        (await anonymous.DeleteAsync($"{endpoint}?version={task.Version}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var blocked = await owner.DeleteAsync($"{endpoint}?version={task.Version}");
        blocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blocked.Content.ReadAsStringAsync()).Should().Contain("Tasks with comments or replies cannot be permanently deleted.");
        (await GetCommentsAsync(owner, workspace.Endpoint)).Should().ContainSingle();

        // Authors must reactivate the task to remove comments under the existing write rules.
        (await owner.PatchAsJsonAsync($"{endpoint}/active-state", new UpdateTaskActiveStateRequest(true, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        if (reply is not null)
        {
            (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await owner.DeleteAsync($"{workspace.Endpoint}/{reply.Id}?version={reply.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        task = await GetJsonAsync<GetTaskDetailsResponse>(owner, endpoint);
        (await owner.PatchAsJsonAsync($"{endpoint}/active-state", new UpdateTaskActiveStateRequest(false, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        task = await GetJsonAsync<GetTaskDetailsResponse>(owner, endpoint);
        (await GetCommentsAsync(owner, workspace.Endpoint)).Should().BeEmpty();
        var historyBlocked = await owner.DeleteAsync($"{endpoint}?version={task.Version}");
        historyBlocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await historyBlocked.Content.ReadAsStringAsync())
            .Should().Contain("Tasks with significant activity history cannot be permanently deleted.");
        (await owner.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SameAuthorAcrossClients_StaleMutationsCannotOverwriteOrRecreateComments_OrChangeTaskVersion()
    {
        var notifications = new RecordingBoardChangeNotifier();
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IBoardChangeNotifier>(notifications))));
        using var first = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        using var second = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var user = await RegisterAsync(first);
        Authenticate(first, user.Token);
        Authenticate(second, user.Token);
        var workspace = await CreateWorkspaceAsync(first);
        notifications.Count = 0;
        uint taskVersion;
        await using (var db = CreateKanbanDbContext())
            taskVersion = await db.TaskItems.Where(t => t.Id == workspace.TaskId).Select(t => t.Version).SingleAsync();

        var original = await PostJsonAsync<TaskCommentResponse>(first, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        var endpoint = $"{workspace.Endpoint}/{original.Id}";
        var stale = await GetJsonAsync<KanbanCore.Application.Features.TaskComments.Get.TaskCommentContentResponse>(second, endpoint);
        // Task edits must not invalidate a comment token held by another tab.
        await using (var db = CreateKanbanDbContext())
        {
            var task = await db.TaskItems.SingleAsync(t => t.Id == workspace.TaskId);
            task.UpdateDetails("Renamed task", task.Description, task.AssigneeUserId, task.StatusId, task.DueDate);
            await db.SaveChangesAsync();
            task.Version.Should().NotBe(taskVersion);
            taskVersion = task.Version;
            (await db.TaskComments.SingleAsync(c => c.Id == original.Id)).Version.Should().Be(stale.Version);
        }
        var savedResponse = await first.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("First tab edit", original.Version));
        savedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = await savedResponse.Content.ReadFromJsonAsync<KanbanCore.Application.Features.TaskComments.Get.TaskCommentContentResponse>();
        saved.Should().NotBeNull();
        var latest = await GetJsonAsync<KanbanCore.Application.Features.TaskComments.Get.TaskCommentContentResponse>(second, endpoint);
        saved.Should().BeEquivalentTo(latest, options => options.Excluding(snapshot => snapshot.UpdatedAt));
        // PostgreSQL stores timestamps at microsecond precision.
        saved!.UpdatedAt.Should().BeCloseTo(latest.UpdatedAt, TimeSpan.FromMicroseconds(1));
        latest.Content.Should().Be("First tab edit");
        latest.Version.Should().NotBe(stale.Version);
        latest.IsEdited.Should().BeTrue();

        var update = await second.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Stale draft", stale.Version));
        update.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await update.Content.ReadAsStringAsync()).Should().Contain("Comment was modified");
        var delete = await second.DeleteAsync($"{endpoint}?version={stale.Version}");
        delete.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delete.Content.ReadAsStringAsync()).Should().Contain("Comment was modified");
        (await second.PutAsJsonAsync(endpoint, new { content = "Missing version" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await second.DeleteAsync($"{endpoint}?version=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using (var db = CreateKanbanDbContext())
        {
            (await db.TaskComments.SingleAsync(c => c.Id == original.Id)).Content.Should().Be("First tab edit");
            (await db.TaskCommentRevisions.Where(r => r.CommentId == original.Id).ToListAsync())
                .Should().ContainSingle().Which.Content.Should().Be("Original");
            (await db.TaskItems.SingleAsync(t => t.Id == workspace.TaskId)).Version.Should().Be(taskVersion);
        }

        (await first.DeleteAsync($"{endpoint}?version={latest.Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deletedUpdate = await second.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Do not recreate", latest.Version));
        deletedUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await deletedUpdate.Content.ReadAsStringAsync()).Should().Contain("Comment was deleted");
        (await second.DeleteAsync($"{endpoint}?version={latest.Version}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await second.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using (var db = CreateKanbanDbContext())
        {
            (await db.TaskComments.AnyAsync(c => c.Id == original.Id)).Should().BeFalse();
            (await db.TaskCommentRevisions.AnyAsync(r => r.CommentId == original.Id)).Should().BeFalse();
            (await db.TaskItems.SingleAsync(t => t.Id == workspace.TaskId)).Version.Should().Be(taskVersion);
        }
        notifications.Count.Should().Be(0, "comment hints must not publish task or board invalidations");
        notifications.Comments.Select(hint => hint.Reason).Should().Equal("created", "updated", "deleted");
        notifications.Comments.Should().OnlyContain(hint => hint.ProjectId == workspace.ProjectId
            && hint.BoardId == workspace.BoardId && hint.TaskId == workspace.TaskId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommentsAndReplies_PublishOnlyCommittedChanges_EvenWhenPublicationFails(bool failPublication)
    {
        var notifications = new RecordingBoardChangeNotifier { FailComments = failPublication };
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IBoardChangeNotifier>(notifications))));
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        Authenticate(client, (await RegisterAsync(client)).Token);
        var workspace = await CreateWorkspaceAsync(client);
        var root = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var reply = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        (await client.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Invalid parent", Guid.NewGuid())))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        notifications.Comments.Should().HaveCount(2);
        var endpoint = $"{workspace.Endpoint}/{reply.Id}";
        var updated = await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Changed reply", reply.Version));
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var latest = await GetJsonAsync<KanbanCore.Application.Features.TaskComments.Get.TaskCommentContentResponse>(client, endpoint);
        latest.Content.Should().Be("Changed reply");
        (await client.DeleteAsync($"{endpoint}?version={latest.Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        notifications.Comments.Select(hint => hint.Reason).Should().Equal("created", "created", "updated", "deleted", "deleted");
        notifications.Comments.Should().OnlyContain(hint => hint.ProjectId == workspace.ProjectId
            && hint.BoardId == workspace.BoardId && hint.TaskId == workspace.TaskId);
        (await GetCommentsAsync(client, workspace.Endpoint)).Should().BeEmpty();
    }

    [Fact]
    public async Task MembersCanComment_ButOnlyAuthorsCanEditAndDelete_EvenForOwnersAndAdmins()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        using var member = CreateClient(factory);
        using var admin = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        Authenticate(admin, (await LoginAsync(admin, "Administrator", "Admin:12345!")).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        await using (var identity = CreateAppDbContext())
        {
            var adminId = await identity.Users.Where(u => u.UserName == "Administrator").Select(u => u.Id).SingleAsync();
            await AddMemberAsync(owner, workspace.ProjectId, adminId);
        }
        var comment = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest(" Member comment "));
        comment.AuthorUserId.Should().Be(memberUser.UserId);
        comment.AuthorUserName.Should().Be(memberUser.Username);
        comment.Content.Should().Be("Member comment");
        comment.Version.Should().BeGreaterThan(0);
        comment.IsEdited.Should().BeFalse();
        comment.ReplyCount.Should().Be(0);
        var storedComment = (await GetCommentsAsync(owner, workspace.Endpoint)).Single();
        storedComment.Id.Should().Be(comment.Id);
        storedComment.AuthorDisplayName.Should().BeNull();
        storedComment.AuthorUserName.Should().Be(memberUser.Username);
        foreach (var other in new[] { owner, admin })
        {
            (await other.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Override", comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Updated", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await GetCommentsAsync(member, workspace.Endpoint)).Single();
        updated.Content.Should().Be("Updated");
        updated.IsEdited.Should().BeTrue();
        updated.Version.Should().NotBe(comment.Version);
        updated.CreatedAt.Should().Be(storedComment.CreatedAt);
        updated.UpdatedAt.Should().BeOnOrAfter(comment.UpdatedAt);
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Stale", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using (var db = CreateKanbanDbContext())
        {
            var revisions = await db.TaskCommentRevisions.Where(r => r.CommentId == comment.Id).ToListAsync();
            revisions.Should().ContainSingle().Which.Content.Should().Be("Member comment");
        }
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={updated.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using (var db = CreateKanbanDbContext())
            (await db.TaskCommentRevisions.AnyAsync(r => r.CommentId == comment.Id)).Should().BeFalse();
        (await GetCommentsAsync(member, workspace.Endpoint)).Should().BeEmpty();
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Owner root"));
        var reply = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest("Member reply", root.Id));
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{root.Id}", new UpdateTaskCommentRequest("Override", root.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetCommentsAsync(owner, $"{workspace.Endpoint}/{root.Id}/replies")).Should().Contain(c => c.Id == reply.Id);
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{reply.Id}", new UpdateTaskCommentRequest("Edited reply", reply.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var editedReply = (await GetCommentsAsync(member, $"{workspace.Endpoint}/{root.Id}/replies")).Single();
        editedReply.IsEdited.Should().BeTrue();
        await using (var db = CreateKanbanDbContext())
            (await db.TaskCommentRevisions.SingleAsync(r => r.CommentId == reply.Id)).Content.Should().Be("Member reply");
        (await member.DeleteAsync($"{workspace.Endpoint}/{reply.Id}?version={editedReply.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using (var db = CreateKanbanDbContext())
            (await db.TaskCommentRevisions.AnyAsync(r => r.CommentId == reply.Id)).Should().BeFalse();
        (await GetCommentsAsync(owner, workspace.Endpoint)).Single().ReplyCount.Should().Be(0);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task CommentsRequireCurrentMembership_IncludingForTheirAuthor()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        using var member = CreateClient(factory);
        using var outsider = CreateClient(factory);
        using var anonymous = CreateClient(factory);
        using var admin = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        Authenticate(outsider, (await RegisterAsync(outsider)).Token);
        Authenticate(admin, (await LoginAsync(admin, "Administrator", "Admin:12345!")).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        var comment = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        (await owner.DeleteAsync($"/api/projects/{workspace.ProjectId}/members/{memberUser.UserId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var denied in new[] { member, outsider, admin, anonymous })
        {
            var expected = denied == anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound;
            (await denied.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(expected);
            (await denied.GetAsync($"{workspace.Endpoint}/{comment.Id}")).StatusCode.Should().Be(expected);
            (await denied.GetAsync($"{workspace.Endpoint}/{comment.Id}/replies")).StatusCode.Should().Be(expected);
            (await denied.GetAsync($"{workspace.Endpoint}/{comment.Id}/revisions")).StatusCode.Should().Be(expected);
            (await denied.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("New"))).StatusCode.Should().Be(expected);
            (await denied.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Changed", comment.Version)))
                .StatusCode.Should().Be(expected);
            (await denied.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
                .StatusCode.Should().Be(expected);
        }
        (await GetCommentsAsync(owner, workspace.Endpoint)).Single().Content.Should().Be("Original");
    }

    [Fact]
    public async Task CommentSnapshot_ReportsCurrentReplyCounts_WithoutChangingConcurrencyTokens()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        Authenticate(client, (await RegisterAsync(client)).Token);
        var workspace = await CreateWorkspaceAsync(client);
        var root = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var endpoint = $"{workspace.Endpoint}/{root.Id}";
        var before = await GetJsonAsync<TaskCommentSnapshotResponse>(client, endpoint);
        before.ReplyCount.Should().Be(0);
        uint taskVersion;
        await using (var db = CreateKanbanDbContext())
            taskVersion = await db.TaskItems.Where(task => task.Id == workspace.TaskId).Select(task => task.Version).SingleAsync();

        var reply = await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        await PostJsonAsync<TaskCommentResponse>(client, workspace.Endpoint, new CreateTaskCommentRequest("Nested reply", reply.Id));
        var withReplies = await GetJsonAsync<TaskCommentSnapshotResponse>(client, endpoint);
        withReplies.ReplyCount.Should().Be(2);
        withReplies.Version.Should().Be(before.Version);
        (await GetJsonAsync<TaskCommentSnapshotResponse>(client, $"{workspace.Endpoint}/{reply.Id}"))
            .ReplyCount.Should().Be(0);

        (await client.DeleteAsync($"{workspace.Endpoint}/{reply.Id}?version={reply.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await GetJsonAsync<TaskCommentSnapshotResponse>(client, endpoint);
        afterDelete.ReplyCount.Should().Be(1);
        afterDelete.Version.Should().Be(before.Version);
        await using (var db = CreateKanbanDbContext())
            (await db.TaskItems.Where(task => task.Id == workspace.TaskId).Select(task => task.Version).SingleAsync())
                .Should().Be(taskVersion);

        var update = await client.PutAsJsonAsync(endpoint, new UpdateTaskCommentRequest("Edited root", afterDelete.Version));
        update.StatusCode.Should().Be(HttpStatusCode.OK);
        var updateJson = await update.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        updateJson.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "id", "content", "version", "updatedAt", "isEdited");
        var afterUpdate = await GetJsonAsync<TaskCommentSnapshotResponse>(client, endpoint);
        afterUpdate.ReplyCount.Should().Be(1);
        afterUpdate.Content.Should().Be("Edited root");
        afterUpdate.Version.Should().NotBe(before.Version);
    }

    [Fact]
    public async Task RepliesResolveToRoot_AndCrossTaskOrProjectRelationshipsAreRejected()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var otherProject = await CreateWorkspaceAsync(owner);
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var reply = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        var nested = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Nested", reply.Id));
        reply.ParentCommentId.Should().Be(root.Id);
        nested.ParentCommentId.Should().Be(root.Id);
        var secondTask = await PostJsonAsync<CreateTaskResponse>(owner, $"/api/boards/{workspace.BoardId}/tasks",
            new CreateTaskRequest(workspace.ColumnId, "Second task", null, null, 2, workspace.StatusId, DateTime.UtcNow.AddDays(1)));
        var sameProjectEndpoint = $"/api/boards/{workspace.BoardId}/tasks/{secondTask.Id}/comments";
        foreach (var endpoint in new[] { sameProjectEndpoint, otherProject.Endpoint })
        {
            (await owner.PostAsJsonAsync(endpoint, new CreateTaskCommentRequest("Invalid", root.Id)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.PutAsJsonAsync($"{endpoint}/{root.Id}", new UpdateTaskCommentRequest("Invalid", root.Version)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.DeleteAsync($"{endpoint}/{root.Id}?version={root.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.GetAsync($"{endpoint}/{root.Id}/revisions"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.GetAsync($"{endpoint}/{root.Id}"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Missing", Guid.NewGuid())))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        foreach (var child in new[] { reply, nested })
            (await owner.DeleteAsync($"{workspace.Endpoint}/{child.Id}?version={child.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("task")]
    [InlineData("board")]
    [InlineData("project")]
    public async Task InactiveParents_AllowOwnerReadsButRejectCommentWrites(string inactiveEntity)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var comment = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        using var member = CreateClient(factory);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            if (inactiveEntity == "task")
                (await db.TaskItems.SingleAsync(t => t.Id == workspace.TaskId)).SetActiveState(false);
            else if (inactiveEntity == "board")
                (await db.Boards.SingleAsync(b => b.Id == workspace.BoardId)).Deactivate();
            else
                (await db.Projects.SingleAsync(p => p.Id == workspace.ProjectId)).Deactivate();
            await db.SaveChangesAsync();
        }
        (await owner.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(
            inactiveEntity == "project" ? HttpStatusCode.Conflict : HttpStatusCode.OK);
        (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Blocked")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Blocked", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ContentMustBeNonBlankAndWithinLengthLimit()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var comment = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint,
            new CreateTaskCommentRequest(new string('a', 4000)));
        foreach (var content in new[] { null, "", " \r\n\t ", new string('a', 4001) })
        {
            (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest(content!)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest(content!, comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pagination_UsesStableOrdering_WhenTimestampsTieAndEarlierRecordsChange(bool replies)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        var user = await RegisterAsync(owner);
        Authenticate(owner, user.Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var endpoint = replies ? $"{workspace.Endpoint}/{root.Id}/replies" : workspace.Endpoint;
        var timestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = CreateKanbanDbContext())
        {
            var parent = replies ? await db.TaskComments.SingleAsync(c => c.Id == root.Id) : null;
            for (var i = 0; i < 45; i++)
                db.Add(new TaskComment(workspace.TaskId, user.UserId, $"Comment {i}", parent));
            await db.SaveChangesAsync();
            await db.TaskComments.Where(c => c.TaskId == workspace.TaskId && c.Id != root.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, timestamp).SetProperty(c => c.UpdatedAt, timestamp));
        }

        List<Guid> expectedIds;
        await using (var db = CreateKanbanDbContext())
            expectedIds = await db.TaskComments.Where(c => c.TaskId == workspace.TaskId
                    && c.ParentCommentId == (replies ? root.Id : (Guid?)null))
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Select(c => c.Id).ToListAsync();

        var page = await GetJsonAsync<TaskCommentPageResponse>(owner, endpoint);
        page.Items.Should().HaveCount(20);
        page.Items.Select(c => c.Id).Should().Equal(expectedIds.Take(20));
        page.NextCursor.Should().NotBeNull();
        var received = page.Items.Select(c => c.Id).ToList();

        // Removing the cursor row must not invalidate the position or shift later pages.
        var last = page.Items[^1];
        (await owner.DeleteAsync($"{workspace.Endpoint}/{last.Id}?version={last.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var first = page.Items[0];
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{first.Id}", new UpdateTaskCommentRequest("Edited", first.Version)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var added = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint,
            new CreateTaskCommentRequest("Appended", replies ? root.Id : null));
        expectedIds.Add(added.Id);

        while (page.NextCursor is not null)
        {
            page = await GetJsonAsync<TaskCommentPageResponse>(owner,
                $"{endpoint}?cursor={Uri.EscapeDataString(page.NextCursor)}");
            page.Items.Count.Should().BeLessThanOrEqualTo(20);
            received.AddRange(page.Items.Select(c => c.Id));
        }
        received.Should().Equal(expectedIds).And.OnlyHaveUniqueItems();
        var roots = await GetCommentsAsync(owner, workspace.Endpoint);
        roots.Should().OnlyContain(c => c.ParentCommentId == null);
        if (replies)
            roots.Single().ReplyCount.Should().Be(45);
    }

    [Fact]
    public async Task Paging_ValidatesSizeCursorAndParentScope()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var second = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Second"));
        var reply = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Another reply", root.Id));
        var roots = await GetJsonAsync<TaskCommentPageResponse>(owner, $"{workspace.Endpoint}?pageSize=1");
        roots.Items.Should().ContainSingle().Which.ReplyCount.Should().Be(2);
        var replies = await GetJsonAsync<TaskCommentPageResponse>(owner, $"{workspace.Endpoint}/{root.Id}/replies?pageSize=1");
        replies.Items.Should().ContainSingle().Which.ReplyCount.Should().Be(0);
        var rootCursor = Uri.EscapeDataString(roots.NextCursor!);
        var replyCursor = Uri.EscapeDataString(replies.NextCursor!);
        foreach (var suffix in new[] { "?pageSize=0", "?pageSize=101", "?pageSize=-1", "?cursor=invalid", "?cursor=e30=" })
            (await owner.GetAsync(workspace.Endpoint + suffix)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"{workspace.Endpoint}/{root.Id}/replies?cursor={rootCursor}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"{workspace.Endpoint}/{second.Id}/replies?cursor={replyCursor}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"{workspace.Endpoint}/{reply.Id}/replies"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"{workspace.Endpoint}/{Guid.NewGuid()}/replies"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var empty = await GetJsonAsync<TaskCommentPageResponse>(owner, $"{workspace.Endpoint}/{second.Id}/replies");
        empty.Items.Should().BeEmpty();
        empty.NextCursor.Should().BeNull();
        var other = await CreateWorkspaceAsync(owner);
        (await owner.GetAsync($"{other.Endpoint}?cursor={rootCursor}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"{other.Endpoint}/{root.Id}/replies"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MissingTasksAndComments_ReturnNotFound()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var missingTaskEndpoint = $"/api/boards/{workspace.BoardId}/tasks/{Guid.NewGuid()}/comments";
        (await owner.GetAsync(missingTaskEndpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.PostAsJsonAsync(missingTaskEndpoint, new CreateTaskCommentRequest("Missing")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var endpoint in new[] { workspace.Endpoint, missingTaskEndpoint })
        {
            (await owner.PutAsJsonAsync($"{endpoint}/{Guid.NewGuid()}", new UpdateTaskCommentRequest("Missing", 1)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.DeleteAsync($"{endpoint}/{Guid.NewGuid()}?version=1"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task History_PreservesConsecutiveEditsWithReplies_AndRejectsFailedEditsAndMutation()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        var user = await RegisterAsync(owner);
        Authenticate(owner, user.Token);
        await using (var identity = CreateAppDbContext())
        {
            (await identity.Users.SingleAsync(u => u.Id == user.UserId)).SetDisplayName("Comment Author");
            await identity.SaveChangesAsync();
        }
        using var member = CreateClient(factory);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        var workspace = await CreateWorkspaceAsync(owner);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        var original = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        original.AuthorDisplayName.Should().Be("Comment Author");
        original.AuthorUserName.Should().Be(user.Username);
        await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest("Reply", original.Id));
        var endpoint = $"{workspace.Endpoint}/{original.Id}/revisions";
        (await GetJsonAsync<List<TaskCommentRevisionResponse>>(member, endpoint)).Should().BeEmpty();
        var current = original;
        foreach (var content in new[] { "Second", "Latest" })
        {
            var savedResponse = await owner.PutAsJsonAsync($"{workspace.Endpoint}/{original.Id}", new UpdateTaskCommentRequest(content, current.Version));
            savedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var saved = await savedResponse.Content.ReadFromJsonAsync<KanbanCore.Application.Features.TaskComments.Get.TaskCommentContentResponse>();
            saved.Should().NotBeNull();
            current = (await GetCommentsAsync(owner, workspace.Endpoint)).Single();
            saved!.Version.Should().Be(current.Version);
            saved.Content.Should().Be(content);
            current.AuthorDisplayName.Should().Be("Comment Author");
            current.AuthorUserName.Should().Be(user.Username);
        }
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{original.Id}", new UpdateTaskCommentRequest("Stale", original.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{original.Id}", new UpdateTaskCommentRequest(" ", current.Version)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{original.Id}", new UpdateTaskCommentRequest("Forbidden", current.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var history = await GetJsonAsync<List<TaskCommentRevisionResponse>>(member, endpoint);
        history.Select(r => r.Content).Should().Equal("Original", "Second");
        history.Select(r => r.RevisionNumber).Should().Equal(1, 2);
        history.Should().OnlyContain(r => r.EditorUserId == user.UserId && r.CommentId == original.Id);
        history.Select(r => r.ReplacedAt).Should().BeInAscendingOrder();
        history.Should().OnlyContain(r => r.EditorDisplayName == "Comment Author" && r.EditorUserName == user.Username);
        (await GetCommentsAsync(owner, workspace.Endpoint)).Single().Content.Should().Be("Latest");
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, endpoint);
            (await owner.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        }
        (await owner.GetAsync($"{workspace.Endpoint}/{Guid.NewGuid()}/revisions"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed class RecordingBoardChangeNotifier : IBoardChangeNotifier
    {
        public int Count;
        public bool FailComments;
        public List<TaskCommentsChanged> Comments { get; } = [];

        public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default) => Record();
        public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default) => Record();
        public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default) => Record();
        public Task NotifyAsync(TaskCommentsChanged notification, CancellationToken ct = default)
        {
            Comments.Add(notification);
            if (FailComments) throw new InvalidOperationException("Publication failed");
            return Task.CompletedTask;
        }

        public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default) => Record();

        private Task Record()
        {
            Interlocked.Increment(ref Count);
            return Task.CompletedTask;
        }
    }

    private static async Task<IReadOnlyList<TaskCommentResponse>> GetCommentsAsync(HttpClient client, string endpoint)
        => (await GetJsonAsync<TaskCommentPageResponse>(client, endpoint)).Items;

    private static async Task AddMemberAsync(HttpClient owner, Guid projectId, string userId)
        => (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new AddProjectMemberRequest(userId)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

    private static async Task<Workspace> CreateWorkspaceAsync(HttpClient owner)
    {
        var project = await PostJsonAsync<CreateProjectResponse>(owner, "/api/projects", new CreateProjectRequest($"Project {Guid.NewGuid():N}", "Comment workflow tests"));
        var board = await PostJsonAsync<CreateBoardResponse>(owner, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var column = await PostJsonAsync<CreateColumnResponse>(owner, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Backlog"));
        var status = await PostJsonAsync<CreateStatusResponse>(owner, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Open"));
        var task = await PostJsonAsync<CreateTaskResponse>(owner, $"/api/boards/{board.Id}/tasks",
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, DateTime.UtcNow.AddDays(1)));
        return new Workspace(project.Id, board.Id, column.Id, status.Id, task.Id);
    }

    private sealed record Workspace(Guid ProjectId, Guid BoardId, Guid ColumnId, Guid StatusId, Guid TaskId)
    {
        public string Endpoint => $"/api/boards/{BoardId}/tasks/{TaskId}/comments";
    }
}
