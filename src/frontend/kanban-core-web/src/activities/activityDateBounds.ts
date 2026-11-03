const ACTIVITY_FILTER_INTERVAL_MS = 30 * 60 * 1000

export function toActivityDateBound(date: Date, boundary: 'startAt' | 'endAt') {
  const intervalCount = date.getTime() / ACTIVITY_FILTER_INTERVAL_MS
  // Expand outwards so an API precision adjustment never excludes selected time.
  let roundedInterval = Math.floor(intervalCount)
  if (boundary === 'endAt') roundedInterval = Math.ceil(intervalCount)
  return new Date(roundedInterval * ACTIVITY_FILTER_INTERVAL_MS).toISOString()
}
