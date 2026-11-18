export function formatScheduleDate(value: string | null | undefined) {
  return value ? new Date(value).toLocaleDateString(undefined, { timeZone: 'UTC' }) : 'Not set'
}

export function getDueDateState(value: string | null) {
  if (!value) return 'Not set'

  const dueDate = new Date(value)
  const today = new Date()
  const dueDateUtc = Date.UTC(dueDate.getUTCFullYear(), dueDate.getUTCMonth(), dueDate.getUTCDate())
  const todayUtc = Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate())

  return dueDateUtc < todayUtc ? 'Overdue' : 'On track'
}
