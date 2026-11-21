import type { TimelineData, TimelineRange } from '../lib/timeline'

export type AdminHistoryRange = TimelineRange

export type AdminHistory = TimelineData & {
  calculatedAtUtc: string
}
