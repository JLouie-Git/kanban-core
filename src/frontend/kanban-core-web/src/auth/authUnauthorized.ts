import { clearAuthSession } from './authStorage'

type UnauthorizedListener = () => void

const unauthorizedListeners = new Set<UnauthorizedListener>()

export function handleUnauthorized() {
  clearAuthSession()

  for (const listener of unauthorizedListeners) {
    listener()
  }
}

export function subscribeToUnauthorized(listener: UnauthorizedListener) {
  unauthorizedListeners.add(listener)

  return () => {
    unauthorizedListeners.delete(listener)
  }
}
