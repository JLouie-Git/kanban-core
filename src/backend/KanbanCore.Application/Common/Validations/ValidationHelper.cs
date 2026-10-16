using System.Net.Mail;
using System.Text.RegularExpressions;

namespace KanbanCore.Application.Common.Validations
{
    public static class ValidationHelper
    {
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
            return digitCount >= 7 && digitCount <= 15;
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            try
            {
                var addr = new MailAddress(email);
                return addr.Address == email;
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

            if (userName.Length < 3 || userName.Length > 32)
                return false;

            if (!Regex.IsMatch(userName, @"^[a-zA-Z0-9\-._]+$"))
                return false;

            return true;
        }
    }
}
