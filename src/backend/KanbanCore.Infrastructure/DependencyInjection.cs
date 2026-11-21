using KanbanCore.Infrastructure.Options;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KanbanCore.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
        {
            var connectionString = config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing connection string: DefaultConnection");

            // Identity DbContext
            services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString, postgresOptions =>
            {
                postgresOptions.MigrationsHistoryTable("__EFMigrationHistory_Identity");
                postgresOptions.EnableRetryOnFailure();
            }));

            // Kanban DbContext
            services.AddDbContext<KanbanDbContext>(options => options.UseNpgsql(connectionString, postgresOptions =>
            {
                postgresOptions.MigrationsHistoryTable("__EFMigrationHistory_Kanban");
                postgresOptions.EnableRetryOnFailure();
            }));

            services.AddOptions<ProjectOptions>()
                .Bind(config.GetSection(ProjectOptions.SectionName))
                .Validate(options => options.MaxMembershipsPerUser > 0,
                    "Projects:MaxMembershipsPerUser must be greater than zero.")
                .ValidateOnStart();

            services.AddOptions<RefreshTokenOptions>()
                .Bind(config.GetSection(RefreshTokenOptions.SectionName))
                .Validate(options => options.LifetimeDays > 0 && options.LifetimeDays <= 365,
                    "Refresh token lifetime must be between 1 and 365 days.")
                .ValidateOnStart();

            services.AddOptions<AccountLockoutOptions>()
                .Bind(config.GetSection(AccountLockoutOptions.SectionName))
                .Validate(options => options.MaxFailedAccessAttempts > 0, "Lockout failure threshold must be positive.")
                .Validate(options => options.InitialDuration > TimeSpan.Zero &&
                    options.MaximumDuration >= options.InitialDuration &&
                    options.MaximumDuration <= TimeSpan.FromDays(365),
                    "Lockout durations must be positive, maximum >= initial, and maximum <= 365 days.")
                .ValidateOnStart();

            services.AddOptions<IdentityOptions>()
                .Configure<IOptions<AccountLockoutOptions>>((identityOptions, lockoutOptions) =>
                {
                    identityOptions.Lockout.AllowedForNewUsers = true;
                    identityOptions.Lockout.MaxFailedAccessAttempts = lockoutOptions.Value.MaxFailedAccessAttempts;
                    identityOptions.Lockout.DefaultLockoutTimeSpan = lockoutOptions.Value.InitialDuration;
                });

            services.AddHttpContextAccessor();
            services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireDigit = true;

                options.User.RequireUniqueEmail = true;
                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.ProviderName;
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
                options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._";
            })
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddUserStore<ApplicationUserStore>()
                .AddUserManager<ApplicationUserManager>()
                .AddDefaultTokenProviders()
                .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.ProviderName)
                .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);

            services.AddOptions<DataProtectionTokenProviderOptions>()
                .Configure<IOptions<AuthenticationEmailOptions>>((options, emailOptions) =>
                    options.TokenLifespan = emailOptions.Value.TokenLifetime);

            // JWT service impl
            services.AddScoped<IJwtTokenService, JwtTokenService>();

            // Identity related services
            services.AddOptions<RegistrationOptions>()
                .Bind(config.GetSection(RegistrationOptions.SectionName))
                .Validate(registrationOptions =>
                    registrationOptions.QueueCapacity > 0 &&
                    registrationOptions.OtpLifetimeMinutes is > 0 and <= 60 &&
                    registrationOptions.SessionLifetimeMinutes is > 0 and <= 60 &&
                    registrationOptions.MaxOtpAttempts is > 0 and <= 20 &&
                    registrationOptions.MaxOtpResends is >= 0 and <= 10 &&
                    registrationOptions.EmailCooldownSeconds > 0 &&
                    registrationOptions.MaxEmailsPerHour > 0 &&
                    registrationOptions.MaxPendingPerEmail > 0 &&
                    registrationOptions.MaxPendingRegistrations > 0,
                    "Registration lifetimes, attempt limits, throttles and capacity must be valid positive values.")
                .ValidateOnStart();
            services.AddScoped<RegistrationService>();
            services.AddSingleton<RegistrationQueue>();
            services.AddScoped<IRegistrationService>(provider => provider.GetRequiredService<RegistrationService>());
            services.AddScoped<ISecurityEventWriter, SecurityEventLogger>();
            services.AddScoped<IUserProfileService, UserProfileService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IEmailVerificationService, EmailVerificationService>();
            services.AddOptions<PasswordRecoveryOptions>()
                .Bind(config.GetSection(PasswordRecoveryOptions.SectionName))
                .Validate(options => options.QueueCapacity > 0, "Password recovery queue capacity must be positive.")
                .ValidateOnStart();
            services.AddSingleton<PasswordRecoveryQueue>();
            services.AddScoped<PasswordRecoveryService>();
            services.AddScoped<IPasswordRecoveryService>(provider => provider.GetRequiredService<PasswordRecoveryService>());
            services.AddScoped<IAuthTransaction, AuthTransaction>();
            services.AddScoped<IRefreshTokenService, RefreshTokenService>();
            services.AddScoped<RefreshTokenCleanupService>();
            services.AddScoped<IUserService, UserService>();

            // Repository registration
            services.AddScoped<IKanbanUnitOfWork, KanbanUnitOfWork>();
            services.AddScoped<IActivityRepository, ActivityRepository>();
            services.AddScoped<IActivityReadRepository, ActivityReadRepository>();
            services.AddScoped<IAccountActivityReadRepository, AccountActivityReadRepository>();
            services.AddScoped<IUserRegistrationHistoryRepository, UserRegistrationHistoryRepository>();
            services.AddScoped<IProjectRepository, ProjectRepository>();
            services.AddScoped<IDashboardStatisticsRepository, DashboardStatisticsRepository>();
            services.AddScoped<IProjectMemberRepository, ProjectMemberRepository>();
            services.AddScoped<IBoardRepository, BoardRepository>();
            services.AddScoped<IColumnRepository, ColumnRepository>();
            services.AddScoped<IStatusRepository, StatusRepository>();
            services.AddScoped<ITaskRepository, TaskRepository>();
            services.AddScoped<ITaskCommentRepository, TaskCommentRepository>();

            return services;
        }
    }
}
