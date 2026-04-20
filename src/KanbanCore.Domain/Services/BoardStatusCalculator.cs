using KanbanCore.Domain.Enums;

namespace KanbanCore.Domain.Services
{
    public static class BoardStatusCalculator
    {
        public static BoardStatus Calculate(DateTime? startDate, DateTime? endDate)
            => Calculate(startDate, endDate, DateTime.UtcNow.Date);

        public static BoardStatus Calculate(DateTime? startDate, DateTime? endDate, DateTime today)
        {
            var currentDate = today.Date;

            if (!startDate.HasValue || currentDate < startDate.Value.Date)
                return BoardStatus.Pending;

            if (endDate.HasValue && currentDate > endDate.Value.Date)
                return BoardStatus.Overdue;

            return BoardStatus.Ongoing;
        }
    }
}
