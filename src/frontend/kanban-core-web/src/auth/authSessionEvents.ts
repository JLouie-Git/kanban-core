const PASSWORD_CHANGE_SIGN_OUT_CHANNEL = 'kanban-core-password-change-sign-out'
const PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY = 'kanban-core-password-change-sign-out'
const LOGIN_REVISION_STORAGE_KEY = 'kanban-core-login-revision'
let fallbackLoginRevision = 0
const signOutRequestListeners = new Set<() => boolean>()

// Only voluntary sign-out can be cancelled; forced session clearing bypasses this request.
export function requestSignOut() {
  for (const canSignOut of signOutRequestListeners) {
    if (!canSignOut()) return false
  }
  return true
}

export function subscribeToSignOutRequest(canSignOut: () => boolean) {
  signOutRequestListeners.add(canSignOut)
  return () => { signOutRequestListeners.delete(canSignOut) }
}

export function getLoginRevision() {
  try {
    const revision = Number(window.localStorage.getItem(LOGIN_REVISION_STORAGE_KEY))
    return Number.isSafeInteger(revision) && revision >= 0 ? revision : 0
  } catch {
    return fallbackLoginRevision
  }
}

export function advanceLoginRevision() {
  const revision = Math.max(getLoginRevision() + 1, Date.now())
  fallbackLoginRevision = revision
  try {
    window.localStorage.setItem(LOGIN_REVISION_STORAGE_KEY, String(revision))
  } catch {
    // Keep same-tab protection when browser storage is unavailable.
  }
  return revision
}

export function broadcastPasswordChangeSignOut(throughLoginRevision?: number) {
  const message = throughLoginRevision === undefined
    ? 'sign-out'
    : { throughLoginRevision }
  if (typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel(PASSWORD_CHANGE_SIGN_OUT_CHANNEL)
    channel.postMessage(message)
    channel.close()
    return
  }

  try {
    window.localStorage.setItem(
      PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY,
      JSON.stringify({ message, nonce: `${Date.now()}-${Math.random()}` }),
    )
  } catch {
    return
  }
}

export function subscribeToPasswordChangeSignOut(onSignOut: (throughLoginRevision?: number) => void) {
  const handleMessage = (message: unknown) => {
    if (typeof message === 'object' && message !== null && 'throughLoginRevision' in message) {
      const revision = message.throughLoginRevision
      if (typeof revision === 'number' && Number.isSafeInteger(revision) && revision >= 0)
        onSignOut(revision)
      return
    }
    onSignOut()
  }
  if (typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel(PASSWORD_CHANGE_SIGN_OUT_CHANNEL)
    const handleBroadcast = (event: MessageEvent) => handleMessage(event.data)
    channel.addEventListener('message', handleBroadcast)

    return () => {
      channel.removeEventListener('message', handleBroadcast)
      channel.close()
    }
  }

  const handleStorage = (event: StorageEvent) => {
    if (
      event.key === PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY &&
      event.newValue !== null
    ) {
      try {
        handleMessage(JSON.parse(event.newValue).message)
      } catch {
        // Support sign-out events from tabs running the previous version.
        onSignOut()
      }
    }
  }

  window.addEventListener('storage', handleStorage)
  return () => window.removeEventListener('storage', handleStorage)
}
