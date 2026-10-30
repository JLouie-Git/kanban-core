using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class UserProfileService : IUserProfileService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly AppDbContext _dbContext;

        public UserProfileService(UserManager<ApplicationUser> userManager, AppDbContext dbContext)
        {
            _userManager = userManager;
            _dbContext = dbContext;
        }

        public async Task<GetMyProfileResponse> GetByIdAsync(string userId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var userProfile = await _userManager.FindByIdAsync(userId);

            if (userProfile == null)
                throw new NotFoundException("User not found.");

            return new GetMyProfileResponse(
                userProfile.Email,
                userProfile.UserName,
                userProfile.DisplayName,
                userProfile.PhoneNumber,
                userProfile.ConcurrencyStamp,
                userProfile.CreatedAt,
                userProfile.UpdatedAt,
                userProfile.EmailConfirmed
            );
        }

        public async Task UpdateProfileByIdAsync(UpdateMyProfileRequest request, string userId, CancellationToken ct)
        {
            var userProfile = await _userManager.FindByIdAsync(userId);

            if (userProfile == null)
                throw new NotFoundException("User not found.");

            if (!userProfile.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            var changes = new List<ActivityFieldChangeRequest>();
            var profileChanged = false;
            var displayNameChanged = !string.Equals(userProfile.DisplayName, request.DisplayName, StringComparison.Ordinal);

            if (displayNameChanged) {
                var oldDisplayName = userProfile.DisplayName;
                userProfile.SetDisplayName(request.DisplayName);
                changes.Add(new(ActivityFieldNames.UserAccount.DisplayName, oldDisplayName, userProfile.DisplayName));
                profileChanged = true;
            }

            var newNormalizedUserName = _userManager.NormalizeName(request.UserName);
            if (!string.Equals(userProfile.NormalizedUserName, newNormalizedUserName, StringComparison.Ordinal)) {
                changes.Add(new(ActivityFieldNames.UserAccount.UserName, userProfile.UserName, request.UserName));
                userProfile.UserName = request.UserName;
                userProfile.NormalizedUserName = newNormalizedUserName;
                profileChanged = true;
            }

            if (!string.Equals(userProfile.PhoneNumber, request.PhoneNumber, StringComparison.Ordinal)) {
                changes.Add(new(ActivityFieldNames.UserAccount.PhoneNumber, userProfile.PhoneNumber, request.PhoneNumber));
                userProfile.PhoneNumber = request.PhoneNumber;
                userProfile.PhoneNumberConfirmed = false;
                profileChanged = true;
            }

            if (profileChanged && !displayNameChanged) {
                userProfile.MarkUpdated();
            }

            if (!profileChanged)
                throw new InvalidInputException("No changes detected.");

            _dbContext.Entry(userProfile)
                .Property(x => x.ConcurrencyStamp).OriginalValue = request.ConcurrencyStamp;

            // Set new concurrency stamp
            userProfile.ConcurrencyStamp = await _userManager.GenerateConcurrencyStampAsync(userProfile);

            UserAccountActivity.Record(_dbContext, ActivityEventType.UserAccountProfileUpdated, userId, userId, changes);

            try {
                await _dbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("User was modified by another request.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw pgEx.ConstraintName switch {
                    "UserNameIndex" => new ConflictException("Username is already taken."),
                    "EmailIndex" => new ConflictException("Email is already taken."),
                    _ => new ConflictException("A unique value is already in use.")
                };
            }
        }

        public async Task ChangeMyEmailAsync(
            ChangeMyEmailRequest request,
            string userId,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var user = await _userManager.FindByIdAsync(userId)
                ?? throw new NotFoundException("User not found.");
            if (!user.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");
            if (!await _userManager.CheckPasswordAsync(user, request.CurrentPassword))
                throw new ArgumentException("Current password is incorrect.");

            var normalizedEmail = _userManager.NormalizeEmail(request.Email);
            if (string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
                throw new InvalidInputException("No email changes detected.");
            var existingUser = await _userManager.FindByEmailAsync(request.Email);
            if (existingUser is not null && existingUser.Id != user.Id)
                throw new ConflictException("Email is already taken.");

            _dbContext.Entry(user).Property(x => x.ConcurrencyStamp).OriginalValue = request.ConcurrencyStamp;
            var changes = new List<ActivityFieldChangeRequest> {
                new(ActivityFieldNames.UserAccount.Email, user.Email, request.Email)
            };
            if (user.EmailConfirmed)
                changes.Add(new(ActivityFieldNames.UserAccount.EmailConfirmed, "True", "False"));
            user.Email = request.Email;
            user.NormalizedEmail = normalizedEmail;
            user.EmailConfirmed = false;
            user.MarkUpdated();
            user.ConcurrencyStamp = await _userManager.GenerateConcurrencyStampAsync(user);
            UserAccountActivity.Record(_dbContext, ActivityEventType.UserAccountProfileUpdated, userId, userId, changes);
            try {
                await _dbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("User was modified by another request. Refresh your profile and try again.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pg &&
                    pg.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new ConflictException("Email is already taken.");
            }
        }

        public async Task ChangeMyPasswordAsync(ChangeMyPasswordRequest request, string userId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var userProfile = await _userManager.FindByIdAsync(userId);

            if (userProfile == null)
                throw new NotFoundException("User not found.");

            if (!userProfile.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            var currentPasswordIsValid = await _userManager.CheckPasswordAsync(userProfile, request.CurrentPassword);
            if (!currentPasswordIsValid)
                throw new ArgumentException("Current password is incorrect");

            var newPasswordVerification = _userManager.PasswordHasher.VerifyHashedPassword(
                userProfile,
                userProfile.PasswordHash!,
                request.NewPassword);
            if (newPasswordVerification != PasswordVerificationResult.Failed)
                throw new ArgumentException("New password must be different from the current password.");

            ct.ThrowIfCancellationRequested();

            if (_dbContext.Database.IsRelational()) {
                var strategy = _dbContext.Database.CreateExecutionStrategy();
                // Change credentials and revoke sessions within each transaction attempt.
                async Task<bool> ChangePasswordAsync(
                    (string UserId, ChangeMyPasswordRequest Request) state,
                    CancellationToken transactionCt)
                {
                    _dbContext.ChangeTracker.Clear();
                    var transactionalUser = await _userManager.FindByIdAsync(state.UserId)
                        ?? throw new NotFoundException("User not found.");

                    await ChangePasswordAndRevokeRefreshTokensAsync(
                        transactionalUser,
                        state.Request,
                        transactionCt);
                    return true;
                }

                await ExecutionStrategyExtensions.ExecuteInTransactionAsync(
                    strategy: strategy,
                    state: (UserId: userId, Request: request),
                    operation: ChangePasswordAsync,
                    // Confirm the credential change after an uncertain commit.
                    verifySucceeded: async (state, verificationCt) => await PasswordChangeWasCommittedAsync(
                        state.UserId,
                        state.Request.NewPassword,
                        verificationCt),
                    // Keep credential and session changes under serializable isolation.
                    beginTransaction: (context, transactionCt) =>
                        context.Database.BeginTransactionAsync(IsolationLevel.Serializable, transactionCt),
                    cancellationToken: ct);
                return;
            }

            await ChangePasswordAndRevokeRefreshTokensAsync(userProfile, request, ct);
        }

        public async Task<IList<string>> GetUserRolesAsync(string userId)
        {
            var userProfile = await _userManager.FindByIdAsync(userId);
            if (userProfile is null)
                throw new NotFoundException("User not found.");

            return await _userManager.GetRolesAsync(userProfile);
        }

        private async Task<bool> PasswordChangeWasCommittedAsync(
            string userId,
            string newPassword,
            CancellationToken ct)
        {
            _dbContext.ChangeTracker.Clear();
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null || !await _userManager.CheckPasswordAsync(user, newPassword))
                return false;

            var now = DateTime.UtcNow;
            return !await _dbContext.RefreshTokens
                .AsNoTracking()
                .AnyAsync(token =>
                    token.UserId == userId &&
                    token.RevokedAt == null &&
                    token.ExpiresAt > now,
                    ct);
        }

        private async Task ChangePasswordAndRevokeRefreshTokensAsync(
            ApplicationUser user,
            ChangeMyPasswordRequest request,
            CancellationToken ct)
        {
            var result = await UserAccountActivity.ExecuteIdentityChangeAsync(
                _dbContext,
                ActivityEventType.UserAccountPasswordChanged,
                user.Id,
                operation: () => _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword));

            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Description)));

            var now = DateTime.UtcNow;
            var activeRefreshTokens = await _dbContext.RefreshTokens
                .Where(token =>
                    token.UserId == user.Id &&
                    token.RevokedAt == null &&
                    token.ExpiresAt > now)
                .ToListAsync(ct);

            if (activeRefreshTokens.Count == 0)
                return;

            foreach (var refreshToken in activeRefreshTokens)
                refreshToken.RevokedAt = now;

            await _dbContext.SaveChangesAsync(ct);
        }
    }
}
