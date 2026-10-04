import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { apiClient } from '../../lib/api'

export function VerifyEmailPage() {
  const [parameters, setParameters] = useSearchParams()
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const userId = parameters.get('userId')
  const token = parameters.get('token')

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true)
    setMessage('')
    setError('')
    try {
      if (userId && token) {
        await apiClient.post<void>('/auth/confirm-email', { userId, token })
        setMessage('Your email address is verified. You can continue using KanbanCore.')
        setParameters({}, { replace: true })
      }
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Unable to verify your email. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="auth-card auth-panel" aria-labelledby="verify-title">
      <h1 id="verify-title">Verify your email</h1>
      <p>Confirm the email address for your signed-in account. You can use KanbanCore before verifying your email.</p>
      {message ? <p role="status">{message}</p> : null}
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {userId && token ? <form className="auth-form" onSubmit={submit}>
        <button disabled={busy} type="submit">
          {busy ? 'Please wait...' : 'Confirm email'}
        </button>
      </form> : null}
      <Link to={message ? '/profile?refreshVerification=1' : '/profile'}>
        {message ? 'Return to your profile' : 'Request another verification email from your profile'}
      </Link>
    </section>
  )
}
