using Microsoft.AspNetCore.Identity;

namespace KanbanCore.Infrastructure.Identity;

public sealed class EmailConfirmationTokenProvider
    : IUserTwoFactorTokenProvider<ApplicationUser>
{
    public const string ProviderName = "EmailConfirmation";

    private readonly DataProtectorTokenProvider<ApplicationUser> _tokens;

    public EmailConfirmationTokenProvider(DataProtectorTokenProvider<ApplicationUser> tokens)
    {
        _tokens = tokens;
    }

    public Task<string> GenerateAsync(
        string purpose,
        UserManager<ApplicationUser> manager,
        ApplicationUser user) =>
        _tokens.GenerateAsync(EmailPurpose(purpose, manager, user), manager, user);

    public Task<bool> ValidateAsync(
        string purpose,
        string token,
        UserManager<ApplicationUser> manager,
        ApplicationUser user) =>
        _tokens.ValidateAsync(EmailPurpose(purpose, manager, user), token, manager, user);

    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
        Task.FromResult(false);

    private static string EmailPurpose(string purpose, UserManager<ApplicationUser> manager, ApplicationUser user) =>
        $"{purpose}:{manager.NormalizeEmail(user.Email)}";
}
