using KanbanCore.Application.Features.Activities.GetBoardList;
using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.GetTaskList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.Deactivate;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Boards.Reactivate;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Columns.ActiveState;
using KanbanCore.Application.Features.Columns.Delete;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Features.Auth.EmailVerification;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Me.GetDashboardStatistics;
using KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.GetAvailableUsers;
using KanbanCore.Application.Features.ProjectMembers.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Remove;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Features.Statuses.Reorder;
using Microsoft.Extensions.DependencyInjection;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetStatistics;
using KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;
using KanbanCore.Application.Features.Admin.Projects.GetDetails;
using KanbanCore.Application.Features.Admin.Projects.Lookup;
using KanbanCore.Application.Features.Admin.Users.GetAll;
using KanbanCore.Application.Features.Admin.Users.GetDetails;
using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;
using KanbanCore.Application.Features.Admin.Users.GetStatistics;
using KanbanCore.Application.Features.Admin.Users.Lookup;
using KanbanCore.Application.Features.Admin.Users.Reactivate;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.Admin.Projects.Transfer;
using KanbanCore.Application.Features.ProjectMembers.GetMembers;
using KanbanCore.Application.Features.Admin.Projects.GetMembers;
using KanbanCore.Application.Features.Admin.Projects.Reactivate;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Delete;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Delete;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.Application.Features.TaskComments.GetRevisions;
using KanbanCore.Application.Features.TaskComments.Get;

namespace KanbanCore.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {
            // Activity History
            services.AddScoped<IActivityRecorder, ActivityRecorder>();
            services.AddScoped<GetAccountActivitiesHandler>();
            services.AddScoped<GetProjectActivitiesHandler>();
            services.AddScoped<GetBoardActivitiesHandler>();
            services.AddScoped<GetTaskActivitiesHandler>();

            // Project
            services.AddScoped<CreateProjectHandler>();
            services.AddScoped<GetMyProjectHandler>();
            services.AddScoped<GetProjectDetailsHandler>();
            services.AddScoped<UpdateProjectHandler>();
            services.AddScoped<DeactivateProjectHandler>();
            services.AddScoped<ReactivateProjectHandler>();
            services.AddScoped<TransferProjectOwnerHandler>();
            services.AddScoped<GetProjectOwnerTransferCandidatesHandler>();

            // Board
            services.AddScoped<CreateBoardHandler>();
            services.AddScoped<GetBoardDetailsHandler>();
            services.AddScoped<GetBoardDrawerDetailsHandler>();
            services.AddScoped<GetBoardWorkspaceSummaryHandler>();
            services.AddScoped<GetBoardsHandler>();
            services.AddScoped<GetProjectBoardsHandler>();
            services.AddScoped<UpdateBoardHandler>();
            services.AddScoped<DeactivateBoardHandler>();
            services.AddScoped<ReactivateBoardHandler>();

            // Columns
            services.AddScoped<CreateColumnHandler>();
            services.AddScoped<DeleteColumnHandler>();
            services.AddScoped<GetColumnsHandler>();
            services.AddScoped<ReorderColumnHandler>();
            services.AddScoped<UpdateColumnHandler>();
            services.AddScoped<UpdateColumnActiveStateHandler>();

            // Statuses
            services.AddScoped<CreateStatusHandler>();
            services.AddScoped<ReorderStatusHandler>();
            services.AddScoped<DeleteStatusHandler>();
            services.AddScoped<GetStatusesHandler>();
            services.AddScoped<UpdateStatusHandler>();
            services.AddScoped<UpdateStatusActiveStateHandler>();

            // Task Comments
            services.AddScoped<TaskCommentAccessService>();
            services.AddScoped<CreateTaskCommentHandler>();
            services.AddScoped<GetTaskCommentsHandler>();
            services.AddScoped<GetTaskCommentRevisionsHandler>();
            services.AddScoped<GetTaskCommentHandler>();
            services.AddScoped<UpdateTaskCommentHandler>();
            services.AddScoped<DeleteTaskCommentHandler>();

            // Tasks
            services.AddScoped<CreateTaskHandler>();
            services.AddScoped<DeleteTaskHandler>();
            services.AddScoped<GetTaskDetailsHandler>();
            services.AddScoped<GetTasksHandler>();
            services.AddScoped<UpdateTaskPositionHandler>();
            services.AddScoped<UpdateTaskHandler>();
            services.AddScoped<UpdateTaskActiveStateHandler>();

            // User
            services.AddScoped<GetMyProfileHandler>();
            services.AddScoped<GetDashboardStatisticsHandler>();
            services.AddScoped<GetDashboardTaskCompletionHistoryHandler>();
            services.AddScoped<GetDashboardProjectsHandler>();
            services.AddScoped<GetDashboardProjectLookupHandler>();
            services.AddScoped<GetDashboardProjectOutcomesHandler>();
            services.AddScoped<GetDashboardTasksHandler>();
            services.AddScoped<UpdateMyProfileHandler>();
            services.AddScoped<ChangeMyPasswordHandler>();
            services.AddScoped<ChangeMyEmailHandler>();

            // Auth
            services.AddScoped<StartRegistrationHandler>();
            services.AddScoped<VerifyRegistrationHandler>();
            services.AddScoped<ResendRegistrationHandler>();
            services.AddScoped<CompleteRegistrationHandler>();
            services.AddScoped<LoginHandler>();
            services.AddScoped<ConfirmEmailHandler>();

            // Project Members
            services.AddScoped<GetAvailableUsersHandler>();
            services.AddScoped<GetProjectMembersHandler>();
            services.AddScoped<AddProjectMemberHandler>();
            services.AddScoped<AddProjectMembersHandler>();
            services.AddScoped<RemoveProjectMemberHandler>();
            services.AddScoped<ReactivateProjectMemberHandler>();

            // Admin-Users
            services.AddScoped<GetAllUsersHandler>();
            services.AddScoped<GetUserAccountStatisticsHandler>();
            services.AddScoped<GetUserRegistrationHistoryHandler>();
            services.AddScoped<GetUserLookupHandler>();
            services.AddScoped<GetUserDetailsHandler>();
            services.AddScoped<DeactivateUserHandler>();
            services.AddScoped<ReactivateUserHandler>();

            // Admin-Projects
            services.AddScoped<GetAllProjectsHandler>();
            services.AddScoped<GetProjectStatisticsHandler>();
            services.AddScoped<GetProjectCreationHistoryHandler>();
            services.AddScoped<GetProjectLookupHandler>();
            services.AddScoped<GetProjectDetailsAsAdminHandler>();
            services.AddScoped<GetProjectMembersAsAdminHandler>();
            services.AddScoped<TransferProjectOwnershipHandler>();
            services.AddScoped<ReactivateProjectAsAdminHandler>();

            services.AddScoped<IProjectAccessService, ProjectAccessService>();
            services.AddScoped<IBoardReadAccessService, BoardReadAccessService>();

            return services;
        }
    }
}
