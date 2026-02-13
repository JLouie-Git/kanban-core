using KanbanCore.Application.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace KanbanCore.Application.Interfaces
{
    public interface IJwtTokenService
    {
        Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName, IEnumerable<string> roles);
    }
}
