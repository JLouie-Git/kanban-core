using System.Net.Mail;
using System.Text.RegularExpressions;

namespace KanbanCore.Application.Common.Validations
{
    public static class ValidationHelper
    {
        private const int MinimumPhoneNumberDigits = 7;
        private const int MaximumPhoneNumberDigits = 15;
        private const int MinimumUsernameLength = 3;
        private const int MaximumUsernameLength = 32;

        public static void EnsureIdProvided(Guid id, string parameterName, string resourceName)
        {
            if (id == Guid.Empty)
                throw new ArgumentException($"{resourceName} ID is required.", parameterName);
        }

        public static bool IsValidPhoneNumber(string phone)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return false;

            if (!Regex.IsMatch(phone, @"^\+?[0-9\s-]+$"))
                return false;

            if (phone.Count(c => c == '+') > 1)
                return false;

            if (phone.Contains('+') && !phone.StartsWith('+'))
                return false;

            var digitCount = phone.Count(char.IsDigit);
            return digitCount >= MinimumPhoneNumberDigits && digitCount <= MaximumPhoneNumberDigits;
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            try
            {
                var mailAddress = new MailAddress(email);
                return mailAddress.Address == email;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsValidUsername(string? userName)
        {
            if (string.IsNullOrWhiteSpace(userName))
                return false;

            if (userName.Length < MinimumUsernameLength || userName.Length > MaximumUsernameLength)
                return false;

            if (!Regex.IsMatch(userName, @"^[a-zA-Z0-9\-._]+$"))
                return false;

            return true;
        }
    }
}
