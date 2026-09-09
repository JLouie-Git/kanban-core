namespace KanbanCore.Api.Auth;

public static class AuthRateLimitPolicies
{
    public const string Login = "AuthLogin";
    public const string Register = "AuthRegister";
    public const string Refresh = "AuthRefresh";
    public const string Logout = "AuthLogout";
    public const string ChangePassword = "AuthChangePassword";
}
