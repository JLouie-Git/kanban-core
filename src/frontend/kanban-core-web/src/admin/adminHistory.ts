export type AdminHistoryRange = 'Last30Days' | 'CurrentYear' | 'Past5Years'

export type AdminHistory = {
  range: AdminHistoryRange
  calculatedAtUtc: string
  periods: { periodStart: string; count: number }[]
}
