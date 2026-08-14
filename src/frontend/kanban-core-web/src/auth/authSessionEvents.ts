const PASSWORD_CHANGE_SIGN_OUT_CHANNEL = 'kanban-core-password-change-sign-out'
const PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY = 'kanban-core-password-change-sign-out'

export function broadcastPasswordChangeSignOut() {
  if (typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel(PASSWORD_CHANGE_SIGN_OUT_CHANNEL)
    channel.postMessage('sign-out')
    channel.close()
    return
  }

  try {
    window.localStorage.setItem(
      PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY,
      `${Date.now()}-${Math.random()}`,
    )
  } catch {
    return
  }
}

export function subscribeToPasswordChangeSignOut(onSignOut: () => void) {
  if (typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel(PASSWORD_CHANGE_SIGN_OUT_CHANNEL)
    channel.addEventListener('message', onSignOut)

    return () => {
      channel.removeEventListener('message', onSignOut)
      channel.close()
    }
  }

  const handleStorage = (event: StorageEvent) => {
    if (
      event.key === PASSWORD_CHANGE_SIGN_OUT_STORAGE_KEY &&
      event.newValue !== null
    ) {
      onSignOut()
    }
  }

  window.addEventListener('storage', handleStorage)
  return () => window.removeEventListener('storage', handleStorage)
}
