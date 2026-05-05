using KanbanCore.Application.Common.Pagination;

namespace KanbanCore.Application.Common.Validations
{
    public static class PaginationValidator
    {
        public static void Validate(PaginationRequest request)
        {
            if (request.Page < 1)
                throw new ArgumentOutOfRangeException(nameof(request.Page), "Page must be greater than or equal to 1.");

            if (request.PageSize < 1 || request.PageSize > 100)
                throw new ArgumentOutOfRangeException(nameof(request.PageSize), "PageSize must be between 1 and 100.");
        }
    }
}
