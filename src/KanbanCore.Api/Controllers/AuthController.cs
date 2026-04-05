using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Auth.Common;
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
        public async Task<ActionResult<AuthResponse>> Register(
            [FromServices] RegisterHandler handler,
            [FromBody] RegisterRequest request)
        {
            var token = await handler.HandlerAsync(request);
            return Ok(token);
        }

        [HttpPost("login")]
        public async Task<ActionResult<AuthResponse>> Login(
            [FromServices] LoginHandler handler,
            [FromBody] LoginRequest request)
        {
            var token = await handler.HandleAsync(request);
            return Ok(token);
        }
    }
}
