using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Identity;

public sealed class EmailConfirmationTokenProvider(DataProtectorTokenProvider<ApplicationUser> tokens)
    : IUserTwoFactorTokenProvider<ApplicationUser>
{
    public const string ProviderName = "EmailConfirmation";

    public Task<string> GenerateAsync(
        string purpose,
        UserManager<ApplicationUser> manager,
        ApplicationUser user) =>
        tokens.GenerateAsync(EmailPurpose(purpose, manager, user), manager, user);

    public Task<bool> ValidateAsync(
        string purpose,
        string token,
        UserManager<ApplicationUser> manager,
        ApplicationUser user) =>
        tokens.ValidateAsync(EmailPurpose(purpose, manager, user), token, manager, user);

    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
        Task.FromResult(false);

    private static string EmailPurpose(string purpose, UserManager<ApplicationUser> manager, ApplicationUser user) =>
        $"{purpose}:{manager.NormalizeEmail(user.Email)}";
}
