export type TimelineRange = 'Last30Days' | 'CurrentYear' | 'Past5Years'

export type TimelineData = {
  range: TimelineRange
  periods: { periodStart: string; count: number }[]
}
