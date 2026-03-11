using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace KanbanCore.Api.Controllers
{

    [ApiController]
    [Route("auth")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IJwtTokenService _jwt;

        public AuthController(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager, IJwtTokenService jwt)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _jwt = jwt;
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register(RegisterRequest request)
        {
            if (!ValidationHelper.IsValidEmail(request.Email))
                return ValidationProblem("Invalid Email");

            if (!ValidationHelper.IsValidUsername(request.Username))
                return ValidationProblem("Invalid Username");

            var email = request.Email.Trim();
            var username = request.Username.Trim();

            var existingEmail = await _userManager.FindByEmailAsync(email);
            if (existingEmail != null)
                return Conflict("Email already registered.");

            var existingUsername = await _userManager.FindByNameAsync(username);
            if (existingUsername != null)
                return Conflict("Username already taken.");

            var user = new ApplicationUser { Email = email, UserName = username };

            var result = await _userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded)
                return BadRequest(result.Errors);

            const string defaultRole = "User";

            if (!await _roleManager.RoleExistsAsync(defaultRole))
                await _roleManager.CreateAsync(new IdentityRole(defaultRole));

            await _userManager.AddToRoleAsync(user, defaultRole);

            var roles = await _userManager.GetRolesAsync(user);
            var token = await _jwt.CreateTokenAsync(user.Id, user.Email!, user.UserName!, roles);

            return Ok(token);
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Identifier))
                return ValidationProblem("Invalid login");

            var identifier = req.Identifier.Trim();

            ApplicationUser? user;

            if (identifier.Contains('@'))
                user = await _userManager.FindByEmailAsync(identifier);
            else
                user = await _userManager.FindByNameAsync(identifier);

            if (user == null)
                return Unauthorized("Invalid credentials.");

            var ok = await _userManager.CheckPasswordAsync(user, req.Password);
            if (!ok)
                return Unauthorized("Invalid credentials.");

            if (!user.IsActive)
                return Unauthorized("Your account is deactivated and cannot perform this action.");

            var roles = await _userManager.GetRolesAsync(user);
            var token = await _jwt.CreateTokenAsync(user.Id, user.Email!, user.UserName!, roles);

            return Ok(token);
        }
    }
}
