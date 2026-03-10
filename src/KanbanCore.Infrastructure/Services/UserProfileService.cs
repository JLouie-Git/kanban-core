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

        public async Task<GetMyProfileResponse> GetByIdAsync(string userId)
        {
            var result = await _userManager.FindByIdAsync(userId);

            if (result == null)
                throw new InvalidOperationException("User not found.");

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
                throw new ArgumentException("User not found.");

            if (!userProfile.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            userProfile.SetDisplayName(request.DisplayName);

            if (!string.Equals(userProfile.Email, request.Email, StringComparison.Ordinal)) {
                userProfile.Email = request.Email;
                userProfile.NormalizedEmail = _userManager.NormalizeEmail(request.Email);
                userProfile.EmailConfirmed = false;
            }

            if (!string.Equals(userProfile.UserName, request.UserName, StringComparison.Ordinal)) {
                userProfile.UserName = request.UserName;
                userProfile.NormalizedUserName = _userManager.NormalizeName(request.UserName);
            }

            if (!string.Equals(userProfile.PhoneNumber, request.PhoneNumber, StringComparison.Ordinal)) {
                userProfile.PhoneNumber = request.PhoneNumber;
                userProfile.PhoneNumberConfirmed = false;
            }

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

        public async Task<bool> UsernameExist(string userId, string username, CancellationToken ct)
        {
            var normalizedUsername = _userManager.NormalizeName(username);
            return await _dbContext.Users.AnyAsync(x => x.NormalizedUserName == normalizedUsername && x.Id != userId, ct);
        }

        public async Task<bool> EmailExist(string userId, string email, CancellationToken ct)
        {
            var normalizedEmail = _userManager.NormalizeEmail(email);
            return await _dbContext.Users.AnyAsync(x => x.NormalizedEmail == normalizedEmail && x.Id != userId, ct);
        }

        public async Task ChangeMyPassword(ChangeMyPasswordRequest request, string userId)
        {
            var userProfile = await _userManager.FindByIdAsync(userId);

            if (userProfile == null)
                throw new ArgumentException("User not found.");

            if (!userProfile.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            var verifyCurrentPassword = await _userManager.CheckPasswordAsync(userProfile, request.CurrentPassword);
            if (!verifyCurrentPassword)
                throw new ArgumentException("Current password is incorrect");

            var verifyNewPassword = _userManager.PasswordHasher.VerifyHashedPassword(userProfile, userProfile.PasswordHash!, request.NewPassword);
            if (verifyNewPassword != PasswordVerificationResult.Failed)
                throw new ArgumentException("New password must be different from the current password.");

            var result = await _userManager.ChangePasswordAsync(userProfile, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Description)));
        }
    }
}
