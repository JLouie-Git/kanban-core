using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Application.Features.Me.ChangeEmail;

public sealed class ChangeMyEmailHandler
{
    private readonly ICurrentUser _currentUser;
    private readonly IUserProfileService _profiles;

    public ChangeMyEmailHandler(ICurrentUser currentUser, IUserProfileService profiles)
    {
        _currentUser = currentUser;
        _profiles = profiles;
    }

    public Task HandleAsync(ChangeMyEmailRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim();
        if (!ValidationHelper.IsValidEmail(email))
            throw new ArgumentException("Invalid email format.");
        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            throw new ArgumentException("Current password is required.");
        if (string.IsNullOrWhiteSpace(request.ConcurrencyStamp))
            throw new ArgumentException("Refresh your profile before changing email.");
        return _profiles.ChangeMyEmailAsync(request with { Email = email }, _currentUser.UserId, ct);
    }
}
