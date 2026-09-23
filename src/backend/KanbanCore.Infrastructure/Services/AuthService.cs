using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class AuthService : IAuthService
    {
        private readonly ISecurityEventWriter _securityEvents;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;

        public AuthService(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager,
            ISecurityEventWriter securityEvents)
        {
            _securityEvents = securityEvents;
            _userManager = userManager;
            _roleManager = roleManager;
        }

        public async Task<string> CreateUserWithDefaultRoleAsync(RegisterRequest request)
        {
            var user = new ApplicationUser
            {
                Email = request.Email,
                UserName = request.Username
            };

            var result = await _userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                var errors = result.Errors.ToList();
                if (errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
                    throw new IdentityConflictException("Unable to complete registration.");

                throw IdentityOperationException.FromErrors(errors.Select(e => e.Description));
            }

            if (!await _roleManager.RoleExistsAsync(ApplicationUserRoles.User))
            {
                var createRoleResult = await _roleManager.CreateAsync(new IdentityRole(ApplicationUserRoles.User));
                if (!createRoleResult.Succeeded)
                {
                    await RollbackUserCreationAsync(user);
                    throw IdentityOperationException.FromErrors(createRoleResult.Errors.Select(e => e.Description));
                }
            }

            var addToRoleResult = await _userManager.AddToRoleAsync(user, ApplicationUserRoles.User);
            if (!addToRoleResult.Succeeded)
            {
                await RollbackUserCreationAsync(user);
                throw IdentityOperationException.FromErrors(addToRoleResult.Errors.Select(e => e.Description));
            }

            return user.Id;
        }

        public async Task<LoginUserInfo> VerifyLoginCredentialsAsync(LoginRequest request)
        {
            ApplicationUser? user;

            if (request.Identifier.Contains('@'))
                user = await _userManager.FindByEmailAsync(request.Identifier);
            else
                user = await _userManager.FindByNameAsync(request.Identifier);

            if (user is null || !user.IsActive ||
                (_userManager.SupportsUserLockout && await _userManager.IsLockedOutAsync(user)))
            {
                _securityEvents.Write(new(SecurityAction.AuthenticationFailed, SecurityOutcome.Rejected, user?.Id));
                throw new InvalidCredentialsException("Invalid credentials.");
            }

            var ok = await _userManager.CheckPasswordAsync(user, request.Password);
            if (!ok)
            {
                // Record the checked failure even if its lockout update fails or times out.
                _securityEvents.Write(new(SecurityAction.AuthenticationFailed, SecurityOutcome.Rejected, user.Id));
                if (_userManager.SupportsUserLockout && user.LockoutEnabled)
                    await _userManager.AccessFailedAsync(user);

                throw new InvalidCredentialsException("Invalid credentials.");
            }

            if (_userManager.SupportsUserLockout)
            {
                // Always save on success, even with a zero count: a concurrent lockout
                // or account change must cause a concurrency failure, not issue a session.
                user.AccessFailedCount = 0;
                user.LockoutLevel = 0;
                user.LockoutEnd = null;
                var reset = await _userManager.UpdateAsync(user);
                if (!reset.Succeeded)
                {
                    _securityEvents.Write(new(SecurityAction.AuthenticationFailed, SecurityOutcome.Rejected, user.Id));
                    throw new InvalidCredentialsException("Invalid credentials.");
                }
            }

            return new LoginUserInfo(
                user.Id,
                user.Email!,
                user.UserName!,
                user.SecurityStamp!);
        }

        public async Task<bool> UsernameExistAsync(string username)
        {
            var exist = await _userManager.FindByNameAsync(username);
            if (exist is not null)
                return true;
            else
                return false;
        }

        public async Task<bool> EmailExistAsync(string email)
        {
            var exist = await _userManager.FindByEmailAsync(email);
            if (exist is not null)
                return true;
            else
                return false;
        }

        public async Task<bool> RegisteredUserMatchesAsync(string userId, string email, string username)
        {
            var user = await _userManager.FindByIdAsync(userId);

            return user is not null &&
                string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(user.UserName, username, StringComparison.OrdinalIgnoreCase);
        }

        private async Task RollbackUserCreationAsync(ApplicationUser user)
        {
            var deleteResult = await _userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
                throw IdentityOperationException.FromErrors(deleteResult.Errors.Select(e => e.Description));
        }
    }
}
