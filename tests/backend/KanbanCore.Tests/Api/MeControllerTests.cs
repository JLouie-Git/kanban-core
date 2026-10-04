using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Api.Controllers;
using KanbanCore.Application.Common.Abstractions;
using Microsoft.Extensions.Options;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace KanbanCore.Tests.Api
{
    public class MeControllerTests
    {
        [Fact]
        public async Task Get_ShouldReturnOk_WhenHandlerReturnsProfile()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userProfileService = new Mock<IUserProfileService>();
            var userId = "user-1";
            var ct = new CancellationTokenSource().Token;
            var profile = new GetMyProfileResponse(
                "test@example.com",
                "testuser",
                "Test User",
                "09123456789",
                "stamp-1",
                DateTime.UtcNow.AddDays(-1),
                DateTime.UtcNow
            );

            currentUser.Setup(x => x.UserId).Returns(userId);
            userProfileService.Setup(x => x.GetByIdAsync(userId, ct)).ReturnsAsync(profile);

            var handler = new GetMyProfileHandler(currentUser.Object, userProfileService.Object);
            var controller = new MeController();

            var result = await controller.Get(handler, ct);

            var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            okResult.Value.Should().Be(profile);
            userProfileService.Verify(x => x.GetByIdAsync(userId, ct), Times.Once);
        }

        [Fact]
        public async Task Update_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userProfileService = new Mock<IUserProfileService>();
            var userId = "user-1";
            var ct = new CancellationTokenSource().Token;
            var request = new UpdateMyProfileRequest(
                "test@example.com",
                "testuser",
                "Test User",
                "09123456789",
                "stamp-1"
            );

            currentUser.Setup(x => x.UserId).Returns(userId);
            userProfileService
                .Setup(x => x.UpdateProfileByIdAsync(
                    It.IsAny<UpdateMyProfileRequest>(),
                    userId,
                    ct))
                .Returns(Task.CompletedTask);

            var handler = new UpdateMyProfileHandler(currentUser.Object, userProfileService.Object);
            var controller = new MeController();

            var result = await controller.Update(handler, request, ct);

            result.Should().BeOfType<NoContentResult>();
            userProfileService.Verify(
                x => x.UpdateProfileByIdAsync(
                    It.Is<UpdateMyProfileRequest>(r =>
                        r.Email == request.Email &&
                        r.UserName == request.UserName &&
                        r.DisplayName == request.DisplayName &&
                        r.PhoneNumber == request.PhoneNumber &&
                        r.ConcurrencyStamp == request.ConcurrencyStamp),
                    userId,
                    ct),
                Times.Once);
        }

        [Fact]
        public async Task ChangePassword_ShouldReturnNoContent_WhenHandlerSucceeds()
        {
            var currentUser = new Mock<ICurrentUser>();
            var userProfileService = new Mock<IUserProfileService>();
            var userId = "user-1";
            var ct = new CancellationTokenSource().Token;
            var request = new ChangeMyPasswordRequest("CurrentPassword123!", "NewPassword123!");

            currentUser.Setup(x => x.UserId).Returns(userId);
            userProfileService.Setup(x => x.ChangeMyPasswordAsync(request, userId, ct))
                .Returns(Task.CompletedTask);

            var handler = new ChangeMyPasswordHandler(currentUser.Object, userProfileService.Object, Mock.Of<ISecurityEventWriter>());
            var httpContext = new DefaultHttpContext();
            var refreshTokenCookie = new KanbanCore.Api.Auth.RefreshTokenCookie(
                new HttpContextAccessor { HttpContext = httpContext },
                Options.Create(new RefreshTokenOptions()));
            var controller = new MeController();

            var result = await controller.ChangePassword(handler, refreshTokenCookie, request, ct);

            result.Should().BeOfType<NoContentResult>();
            httpContext.Response.Headers.SetCookie.ToString()
                .Should().Contain("kanban_core_refresh_token=");
            userProfileService.Verify(x => x.ChangeMyPasswordAsync(request, userId, ct), Times.Once);
            RefreshCookieAssertions.AssertOptions(httpContext, string.Empty);
        }

        [Fact]
        public void Controller_ShouldRequireAuthorization()
        {
            var attributes = typeof(MeController).GetCustomAttributes(typeof(AuthorizeAttribute), true);

            attributes.Should().NotBeEmpty();
        }
    }
}
