import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError } from './api'

type ErrorMessageFormatter = (error: unknown) => string

type RequestQueryOptions<TData> = {
  enabled?: boolean
  initialData?: TData | null
  clearDataOnLoad?: boolean
  getErrorMessage?: ErrorMessageFormatter
  load: () => Promise<TData>
  onError?: (error: unknown) => void
  onSuccess?: (data: TData) => void
}

type RequestMutationOptions<TVariables, TData> = {
  getErrorMessage?: ErrorMessageFormatter
  mutate: (variables: TVariables) => Promise<TData>
  onError?: (error: unknown) => void
  onSuccess?: (data: TData, variables: TVariables) => void
}

export function toReadableRequestError(
  error: unknown,
  fallback = 'Unable to complete the request. Please try again.',
) {
  if (error instanceof ApiError) {
    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

export function getApiValidationMessages(details: unknown) {
  if (!details || typeof details !== 'object' || !('errors' in details)) {
    return []
  }

  const errors = details.errors

  if (!errors || typeof errors !== 'object') {
    return []
  }

  return Object.values(errors)
    .flatMap(value => Array.isArray(value) ? value : [value])
    .filter((value): value is string => typeof value === 'string' && value.trim().length > 0)
}

export function useRequestQuery<TData>({
  enabled = true,
  initialData = null,
  clearDataOnLoad = false,
  getErrorMessage = toReadableRequestError,
  load,
  onError,
  onSuccess,
}: RequestQueryOptions<TData>) {
  const [data, setData] = useState<TData | null>(initialData)
  const [error, setError] = useState('')
  const [isLoading, setIsLoading] = useState(enabled)
  const requestVersion = useRef(0)

  const reload = useCallback(async (options?: { preserveData?: boolean }) => {
    if (!enabled) {
      if (clearDataOnLoad) {
        setData(null)
      }

      setError('')
      setIsLoading(false)
      return false
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion

    setIsLoading(true)
    setError('')

    if (clearDataOnLoad && !options?.preserveData) {
      setData(null)
    }

    try {
      const nextData = await load()

      if (requestVersion.current !== currentRequestVersion) {
        return false
      }

      setData(nextData)
      onSuccess?.(nextData)
      return true
    } catch (requestError) {
      if (requestVersion.current === currentRequestVersion) {
        if (clearDataOnLoad) {
          setData(null)
        }

        setError(getErrorMessage(requestError))
        onError?.(requestError)
      }

      return false
    } finally {
      if (requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [clearDataOnLoad, enabled, getErrorMessage, load, onError, onSuccess])

  const invalidatePendingRequest = useCallback(() => {
    requestVersion.current += 1
    setIsLoading(false)
  }, [])

  const reset = useCallback((nextData: TData | null = initialData) => {
    requestVersion.current += 1
    setData(nextData)
    setError('')
    setIsLoading(false)
  }, [initialData])

  useEffect(() => {
    let isCurrent = true

    async function loadAfterEffect() {
      await Promise.resolve()

      if (isCurrent) {
        await reload()
      }
    }

    void loadAfterEffect()

    return () => {
      isCurrent = false
      requestVersion.current += 1
    }
  }, [reload])

  return {
    data,
    error,
    isLoading,
    reload,
    invalidatePendingRequest,
    reset,
    setData,
    setError,
  }
}

export function useRequestMutation<TVariables, TData = void>({
  getErrorMessage = toReadableRequestError,
  mutate,
  onError,
  onSuccess,
}: RequestMutationOptions<TVariables, TData>) {
  const [data, setData] = useState<TData | null>(null)
  const [error, setError] = useState('')
  const [isPending, setIsPending] = useState(false)
  const requestVersion = useRef(0)

  const run = useCallback(async (variables: TVariables) => {
    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion

    setIsPending(true)
    setError('')

    try {
      const nextData = await mutate(variables)

      if (requestVersion.current === currentRequestVersion) {
        setData(nextData)
        onSuccess?.(nextData, variables)
      }

      return nextData
    } catch (requestError) {
      if (requestVersion.current === currentRequestVersion) {
        setError(getErrorMessage(requestError))
        onError?.(requestError)
      }

      throw requestError
    } finally {
      if (requestVersion.current === currentRequestVersion) {
        setIsPending(false)
      }
    }
  }, [getErrorMessage, mutate, onError, onSuccess])

  const reset = useCallback(() => {
    requestVersion.current += 1
    setData(null)
    setError('')
    setIsPending(false)
  }, [])

  return {
    data,
    error,
    isPending,
    reset,
    run,
    setError,
  }
}
