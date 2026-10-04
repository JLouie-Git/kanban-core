import { useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { forgotPassword, resetPassword } from '../../auth/authApi'
import { broadcastPasswordChangeSignOut, getLoginRevision } from '../../auth/authSessionEvents'
import { useAuth } from '../../auth/useAuth'

export function PasswordRecoveryPage({ reset = false }: { reset?: boolean }) {
  const { clearLocalSession, getSessionGeneration } = useAuth()
  const [parameters, setParameters] = useSearchParams()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [confirmation, setConfirmation] = useState('')
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [resetCompleted, setResetCompleted] = useState(false)
  const userId = parameters.get('userId')
  const token = parameters.get('token')
  const validLink = Boolean(userId && token)
  const [formLink, setFormLink] = useState({ userId, token })
  const currentLink = useRef(formLink)

  useLayoutEffect(() => {
    currentLink.current = formLink
    return () => { currentLink.current = { userId: null, token: null } }
  }, [formLink])

  if (formLink.userId !== userId || formLink.token !== token) {
    const nextLink = { userId, token }
    setFormLink(nextLink)
    // Keep the success screen when this submission removes its completed link.
    if (!(resetCompleted && userId === null && token === null)) {
      setPassword('')
      setConfirmation('')
      setMessage('')
      setError('')
      setBusy(false)
      setResetCompleted(false)
    }
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    if (reset && password !== confirmation) {
      setError('Passwords must match.')
      return
    }
    setBusy(true)
    const submittedLink = currentLink.current
    const submittedSessionGeneration = getSessionGeneration()
    const submittedLoginRevision = getLoginRevision()
    try {
      if (reset && userId && token) {
        await resetPassword({ userId, token, newPassword: password })
        broadcastPasswordChangeSignOut(submittedLoginRevision)
        if (getSessionGeneration() === submittedSessionGeneration) {
          clearLocalSession()
        }
        if (currentLink.current !== submittedLink) return
        setPassword('')
        setConfirmation('')
        setResetCompleted(true)
        setParameters({}, { replace: true })
        setMessage('Your password has been reset. Sign in with your new password.')
      } else if (!reset) {
        const response = await forgotPassword(email)
        if (currentLink.current !== submittedLink) return
        setMessage(response.message)
      }
    } catch (failure) {
      if (currentLink.current !== submittedLink) return
      setError(failure instanceof Error ? failure.message : 'Unable to complete password recovery. Please try again.')
    } finally {
      if (currentLink.current === submittedLink)
        setBusy(false)
    }
  }

  return (
    <section className="auth-card auth-panel" aria-labelledby="recovery-title">
      <h1 id="recovery-title">{reset ? 'Reset your password' : 'Forgot your password?'}</h1>
      {message ? <p role="status">{message}</p> : null}
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {reset && !validLink && !message ? <p role="alert">This reset link is incomplete. Request a new link.</p> : null}
      {!reset || (validLink && !message) ? <form className="auth-form" onSubmit={submit}>
        {reset ? <>
          <p>Use at least 8 characters, including uppercase and lowercase letters, a digit, and a symbol.</p>
          <div className="auth-field">
            <label htmlFor="new-password">New password</label>
            <input id="new-password" type="password" autoComplete="new-password" required minLength={8}
              maxLength={128} value={password} onChange={event => setPassword(event.target.value)} />
          </div>
          <div className="auth-field">
            <label htmlFor="confirm-password">Confirm password</label>
            <input id="confirm-password" type="password" autoComplete="new-password" required
              value={confirmation} onChange={event => setConfirmation(event.target.value)} />
          </div>
        </> : <div className="auth-field">
          <label htmlFor="recovery-email">Email address</label>
          <input id="recovery-email" type="email" autoComplete="email" required maxLength={256}
            value={email} onChange={event => setEmail(event.target.value)} />
        </div>}
        <button disabled={busy} type="submit">{busy ? 'Please wait...' : reset ? 'Reset password' : 'Send reset link'}</button>
      </form> : null}
      {reset ? <Link to="/forgot-password">Request a new reset link</Link> : null}
      <Link to="/login">Return to sign in</Link>
    </section>
  )
}
