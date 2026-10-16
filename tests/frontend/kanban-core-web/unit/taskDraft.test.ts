import { describe, expect, it } from 'vitest'
import { compareTaskDraft, mergeTaskDraft, type TaskDraft } from '@app/boards/taskDraft'

const original: TaskDraft = {
  title: 'Original', description: '', assigneeUserId: '', columnId: 'column', statusId: 'status', dueDate: '2099-01-01',
}

describe('Task three-way comparison', () => {
  it('omits unchanged fields from the comparison', () => {
    expect(compareTaskDraft(original, original, original)).toEqual([])
  })
  it('preserves user-only changes and accepts server-only changes', () => {
    const draft = { ...original, title: 'My title' }
    const server = { ...original, description: 'Server description' }
    expect(mergeTaskDraft(original, draft, server, {})).toEqual({ ...server, title: 'My title' })
    expect(compareTaskDraft(original, draft, server).map(field => field.key)).toEqual(['title', 'description'])
  })

  it('accepts identical changes without a conflict', () => {
    const changed = { ...original, description: 'Same\nlong text' }
    expect(compareTaskDraft(original, changed, changed)[0].conflict).toBe(false)
    expect(mergeTaskDraft(original, changed, changed, {})).toEqual(changed)
  })

  it('requires an explicit choice for different changes, including cleared values', () => {
    const baseline = { ...original, description: 'Original text' }
    const draft = { ...baseline, description: '' }
    const server = { ...baseline, description: 'Server text' }
    expect(() => mergeTaskDraft(baseline, draft, server, {})).toThrow('Resolve every conflicting field')
    expect(mergeTaskDraft(baseline, draft, server, { description: 'draft' }).description).toBe('')
    expect(mergeTaskDraft(baseline, draft, server, { description: 'server' }).description).toBe('Server text')
  })

  it('uses the confirmed server as the next baseline for repeated reviews', () => {
    const server = { ...original, title: 'Server title' }
    const merged = mergeTaskDraft(original, { ...original, description: 'My text' }, server, {})
    const nextServer = { ...server, description: 'Other text' }
    expect(compareTaskDraft(server, merged, nextServer)[0]).toMatchObject({ key: 'description', conflict: true })
  })
})
