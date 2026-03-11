using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Identity.Constants;
using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Services
{
    public sealed class AuthService : IAuthService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;

        public AuthService(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager)
        {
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
                throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Description)));

            if (!await _roleManager.RoleExistsAsync(ApplicationUserRoles.User))
                await _roleManager.CreateAsync(new IdentityRole(ApplicationUserRoles.User));

            await _userManager.AddToRoleAsync(user, ApplicationUserRoles.User);

            return user.Id;
        }

        public async Task<LoginUserInfo> VerifyLoginCredentialsAsync(LoginRequest request)
        {
            ApplicationUser? user;

            if (request.Identifier.Contains('@'))
                user = await _userManager.FindByEmailAsync(request.Identifier);
            else
                user = await _userManager.FindByNameAsync(request.Identifier);

            if (user is null)
                throw new UnauthorizedAccessException("Invalid credentials.");

            var ok = await _userManager.CheckPasswordAsync(user, request.Password);
            if (!ok)
                throw new UnauthorizedAccessException("Invalid credentials.");

            if (!user.IsActive)
                throw new UnauthorizedAccessException("Your account is deactivated and cannot perform this action.");

            return new LoginUserInfo(user.Id, user.Email!, user.UserName!);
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
    }
}
