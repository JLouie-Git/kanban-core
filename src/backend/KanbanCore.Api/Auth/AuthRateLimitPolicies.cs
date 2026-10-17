namespace KanbanCore.Api.Auth;

public static class AuthRateLimitPolicies
{
    public const string PasswordRecovery = "AuthPasswordRecovery";
    public const string Login = "AuthLogin";
    public const string EmailVerification = "AuthEmailVerification";
    public const string EmailVerificationRequest = "AuthEmailVerificationRequest";
    public const string Register = "AuthRegister";
    public const string RegistrationOperations = "AuthRegistrationOperations";
    public const string Refresh = "AuthRefresh";
    public const string ChangePassword = "AuthChangePassword";
}
