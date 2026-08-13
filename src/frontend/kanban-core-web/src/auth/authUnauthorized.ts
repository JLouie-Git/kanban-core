type UnauthorizedListener = (issuedToken: string | null) => void

const unauthorizedListeners = new Set<UnauthorizedListener>()

export function isUnauthorizedForCurrentSession(
  issuedToken: string | null,
  currentToken: string | null | undefined,
) {
  return issuedToken !== null && issuedToken === currentToken
}

export function handleUnauthorized(_path: string, issuedToken: string | null) {
  for (const listener of unauthorizedListeners) {
    listener(issuedToken)
  }
}

export function subscribeToUnauthorized(listener: UnauthorizedListener) {
  unauthorizedListeners.add(listener)

  return () => {
    unauthorizedListeners.delete(listener)
  }
}
