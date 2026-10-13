using KanbanCore.Application.Common.Pagination;

namespace KanbanCore.Application.Common.Validations
{
    public static class PaginationValidator
    {
        private const int MaximumPageSize = 100;

        public static void Validate(PaginationRequest request)
        {
            if (request.Page < 1)
                throw new ArgumentOutOfRangeException(nameof(request.Page), "Page must be greater than or equal to 1.");

            if (request.PageSize < 1 || request.PageSize > MaximumPageSize)
                throw new ArgumentOutOfRangeException(
                    nameof(request.PageSize),
                    $"PageSize must be between 1 and {MaximumPageSize}.");
        }
    }
}
