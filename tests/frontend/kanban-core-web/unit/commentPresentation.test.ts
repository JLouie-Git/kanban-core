import { describe, expect, it } from 'vitest'
import { getCommentAuthorName, getCommentTimeLabel } from '@app/boards/commentPresentation'

describe('comment presentation', () => {
  const now = Date.parse('2026-10-21T12:00:00Z')

  it.each([
    [0, 'just now'], [30, 'just now'], [60, '1 minute ago'], [120, '2 minutes ago'],
    [3600, '1 hour ago'], [86400, 'yesterday'], [604800, 'last week'],
    [30 * 86400, 'last month'], [365 * 86400, 'last year'], [-60, 'just now'],
  ])('formats %s seconds ago', (seconds, expected) => {
    expect(getCommentTimeLabel(new Date(now - seconds * 1000).toISOString(), now)).toBe(expected)
  })

  it('falls back to an unknown user label without exposing the user ID', () => {
    expect(getCommentAuthorName(null, null)).toBe('Unknown user')
  })
})
