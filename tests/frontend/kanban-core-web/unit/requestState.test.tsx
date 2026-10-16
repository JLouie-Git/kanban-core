import { act, renderHook, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@app/lib/api'
import { toPageResult } from '@app/lib/pagination'
import {
  getApiValidationMessages,
  toReadableRequestError,
  useRequestMutation,
  useRequestQuery,
} from '@app/lib/requestState'

describe('request state utilities', () => {
  it('formats ApiError messages and falls back for network errors', () => {
    expect(toReadableRequestError(
      new ApiError({
        status: 400,
        statusText: 'Bad Request',
        message: 'Name is required.',
      }),
    )).toBe('Name is required.')

    expect(toReadableRequestError(new Error('Failed to fetch'))).toBe(
      'Unable to reach KanbanCore. Please try again.',
    )
  })

  it('extracts validation messages from problem details', () => {
    expect(getApiValidationMessages({
      errors: {
        name: ['Name is required.'],
        description: 'Description is required.',
      },
    })).toEqual(['Name is required.', 'Description is required.'])
  })

  it('normalizes paged and array API responses', () => {
    expect(toPageResult({
      items: [{ id: 'project-1' }],
      page: 2,
      pageSize: 10,
      totalCount: 15,
      totalPages: 2,
    })).toEqual({
      items: [{ id: 'project-1' }],
      pageNumber: 2,
      pageSize: 10,
      totalCount: 15,
      totalPages: 2,
    })

    expect(toPageResult([{ id: 'project-1' }])).toEqual({
      items: [{ id: 'project-1' }],
      pageNumber: 1,
      pageSize: 1,
      totalCount: 1,
      totalPages: 1,
    })
  })
})

describe('useRequestQuery', () => {
  it.each(['success', 'failure'])('invalidates a pending %s without clearing displayed data or firing callbacks', async outcome => {
    let finishPending: (value: string) => void = () => {}
    let failPending: (error: Error) => void = () => {}
    const pending = new Promise<string>((resolve, reject) => { finishPending = resolve; failPending = reject })
    const load = vi.fn().mockResolvedValueOnce('displayed').mockReturnValueOnce(pending).mockResolvedValueOnce('latest')
    const onSuccess = vi.fn()
    const onError = vi.fn()
    const { result } = renderHook(() => useRequestQuery({ load, clearDataOnLoad: true, onSuccess, onError }))
    await waitFor(() => expect(result.current.data).toBe('displayed'))
    onSuccess.mockClear()
    let reload: Promise<boolean>
    act(() => { reload = result.current.reload({ preserveData: true }) })
    expect(result.current.isLoading).toBe(true)

    act(() => result.current.invalidatePendingRequest())
    expect(result.current.isLoading).toBe(false)
    expect(result.current.data).toBe('displayed')
    await act(async () => {
      if (outcome === 'failure') failPending(new Error('Delayed failure.'))
      else finishPending('stale')
      expect(await reload).toBe(false)
    })
    expect(result.current.data).toBe('displayed')
    expect(result.current.error).toBe('')
    expect(onSuccess).not.toHaveBeenCalled()
    expect(onError).not.toHaveBeenCalled()

    await act(async () => { await result.current.reload({ preserveData: true }) })
    expect(result.current.data).toBe('latest')
    expect(onSuccess).toHaveBeenCalledWith('latest')
  })

  it('loads data, exposes standardized loading state, and retries failures', async () => {
    const getErrorMessage = () => 'Readable failure.'
    const load = vi.fn()
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValueOnce('loaded')

    const { result } = renderHook(() => useRequestQuery({
      getErrorMessage,
      load,
    }))

    await waitFor(() => {
      expect(result.current.error).toBe('Readable failure.')
    })
    expect(result.current.isLoading).toBe(false)

    await act(async () => {
      await result.current.reload()
    })

    expect(result.current.data).toBe('loaded')
    expect(result.current.error).toBe('')
    expect(load).toHaveBeenCalledTimes(2)
  })

  it('ignores stale query results after a newer reload completes', async () => {
    let resolveFirst!: (value: string) => void
    let resolveSecond!: (value: string) => void
    const first = new Promise<string>((resolve) => {
      resolveFirst = resolve
    })
    const second = new Promise<string>((resolve) => {
      resolveSecond = resolve
    })
    const load = vi.fn()
      .mockReturnValueOnce(first)
      .mockReturnValueOnce(second)

    const { result } = renderHook(() => useRequestQuery({ load }))

    await waitFor(() => {
      expect(load).toHaveBeenCalledTimes(1)
    })

    await act(async () => {
      const reload = result.current.reload()
      resolveSecond('new data')
      await reload
    })

    await waitFor(() => {
      expect(result.current.data).toBe('new data')
    })

    await act(async () => {
      resolveFirst('stale data')
      await first
    })

    expect(result.current.data).toBe('new data')
  })
})

describe('useRequestMutation', () => {
  it('tracks pending mutation state and records readable errors', async () => {
    const getErrorMessage = () => 'Save failed.'
    let rejectMutation!: (error: Error) => void
    const mutation = new Promise<void>((_, reject) => {
      rejectMutation = reject
    })
    const mutate = vi.fn().mockReturnValueOnce(mutation)

    const { result } = renderHook(() => useRequestMutation({
      getErrorMessage,
      mutate,
    }))

    const run = result.current.run({ id: 'project-1' })

    await waitFor(() => {
      expect(result.current.isPending).toBe(true)
    })

    await act(async () => {
      rejectMutation(new Error('offline'))
      await expect(run).rejects.toThrow('offline')
    })

    expect(result.current.isPending).toBe(false)
    expect(result.current.error).toBe('Save failed.')
  })
})
