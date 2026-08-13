using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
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
            var result = await _userManager.FindByIdAsync(userId);

            if (result == null)
                throw new NotFoundException("User not found.");

            return new GetMyProfileResponse(
                result.Email,
                result.UserName,
                result.DisplayName,
                result.PhoneNumber,
                result.ConcurrencyStamp,
                result.CreatedAt,
                result.UpdatedAt
            );
        }

        public async Task UpdateProfileByIdAsync(UpdateMyProfileRequest request, string userId, CancellationToken ct)
        {
            var userProfile = await _userManager.FindByIdAsync(userId);

            if (userProfile == null)
                throw new NotFoundException("User not found.");

            if (!userProfile.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            var profileChanged = false;
            var displayNameChanged = !string.Equals(userProfile.DisplayName, request.DisplayName, StringComparison.Ordinal);

            if (displayNameChanged) {
                userProfile.SetDisplayName(request.DisplayName);
                profileChanged = true;
            }

            var normalizedEmailNew = _userManager.NormalizeEmail(request.Email);
            if (!string.Equals(userProfile.NormalizedEmail, normalizedEmailNew, StringComparison.Ordinal)) {
                userProfile.Email = request.Email;
                userProfile.NormalizedEmail = normalizedEmailNew;
                userProfile.EmailConfirmed = false;
                profileChanged = true;
            }

            var normalizedUserNameNew = _userManager.NormalizeName(request.UserName);
            if (!string.Equals(userProfile.NormalizedUserName, normalizedUserNameNew, StringComparison.Ordinal)) {
                userProfile.UserName = request.UserName;
                userProfile.NormalizedUserName = normalizedUserNameNew;
                profileChanged = true;
            }

            if (!string.Equals(userProfile.PhoneNumber, request.PhoneNumber, StringComparison.Ordinal)) {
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

            try {
                await _dbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("User was modified by another request.");
            } catch (DbUpdateException ex) 
                when (ex.InnerException is PostgresException pgEx && pgEx.SqlState == PostgresErrorCodes.UniqueViolation) {
                throw pgEx.ConstraintName switch {
                    "UserNameIndex" => new ConflictException("Username is already taken."),
                    "EmailIndex" => new ConflictException("Email is already taken."),
                    _ => new ConflictException("A unique value is already in use.")
                };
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

            var verifyCurrentPassword = await _userManager.CheckPasswordAsync(userProfile, request.CurrentPassword);
            if (!verifyCurrentPassword)
                throw new ArgumentException("Current password is incorrect");

            var verifyNewPassword = _userManager.PasswordHasher.VerifyHashedPassword(userProfile, userProfile.PasswordHash!, request.NewPassword);
            if (verifyNewPassword != PasswordVerificationResult.Failed)
                throw new ArgumentException("New password must be different from the current password.");

            ct.ThrowIfCancellationRequested();

            if (_dbContext.Database.IsRelational())
            {
                var strategy = _dbContext.Database.CreateExecutionStrategy();
                await ExecutionStrategyExtensions.ExecuteInTransactionAsync<
                    (string UserId, ChangeMyPasswordRequest Request),
                    bool>(
                    strategy,
                    (UserId: userId, Request: request),
                    async (state, transactionCt) =>
                    {
                        _dbContext.ChangeTracker.Clear();
                        var transactionalUser = await _userManager.FindByIdAsync(state.UserId)
                            ?? throw new NotFoundException("User not found.");

                        await ChangePasswordAndRevokeRefreshTokensAsync(
                            transactionalUser,
                            state.Request,
                            transactionCt);
                        return true;
                    },
                    async (state, verificationCt) => await PasswordChangeWasCommittedAsync(
                        state.UserId,
                        state.Request.NewPassword,
                        verificationCt),
                    (context, transactionCt) => context.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable,
                        transactionCt),
                    ct);
                return;
            }

            await ChangePasswordAndRevokeRefreshTokensAsync(userProfile, request, ct);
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
            var result = await _userManager.ChangePasswordAsync(
                user,
                request.CurrentPassword,
                request.NewPassword);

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

        public async Task<IList<string>> GetUserRolesAsync(string userId)
        {
            var userProfile = await _userManager.FindByIdAsync(userId);
            if (userProfile is null)
                throw new NotFoundException("User not found.");

            return await _userManager.GetRolesAsync(userProfile);
        }
    }
}
