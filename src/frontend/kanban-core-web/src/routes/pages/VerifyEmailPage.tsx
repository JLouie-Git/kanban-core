import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { confirmEmail } from '../../auth/authApi'

export function VerifyEmailPage() {
  const location = useLocation()
  const navigate = useNavigate()
  const [capturedLink, setCapturedLink] = useState(() => ({
    sourceKey: location.key, parameters: new URLSearchParams(location.hash.slice(1)),
  }))
  const parameters = capturedLink.parameters
  const currentLink = useRef(parameters)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const userId = parameters.get('userId')
  const token = parameters.get('token')

  useEffect(() => {
    if (location.hash || location.search)
      navigate(location.pathname, { replace: true })
  }, [location.hash, location.search, location.pathname, navigate])

  useLayoutEffect(() => {
    currentLink.current = parameters
    return () => { currentLink.current = new URLSearchParams() }
  }, [parameters])

  if (location.hash && capturedLink.sourceKey !== location.key) {
    setCapturedLink({ sourceKey: location.key, parameters: new URLSearchParams(location.hash.slice(1)) })
    setMessage('')
    setError('')
    setBusy(false)
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true)
    setMessage('')
    setError('')
    const submittedLink = parameters
    try {
      if (userId && token) {
        await confirmEmail({ userId, token })
        if (currentLink.current !== submittedLink) return
        setMessage('Your email address is verified. You can continue using KanbanCore.')
        setCapturedLink({ sourceKey: location.key, parameters: new URLSearchParams() })
      }
    } catch (failure) {
      if (currentLink.current !== submittedLink) return
      setError(failure instanceof Error ? failure.message : 'Unable to verify your email. Please try again.')
    } finally {
      if (currentLink.current === submittedLink) setBusy(false)
    }
  }

  return (
    <section className="auth-card auth-panel verify-email-panel" aria-labelledby="verify-title">
      <h1 id="verify-title">Verify your email</h1>
      <p>Confirm the email address for your signed-in account. You can use KanbanCore before verifying your email.</p>
      {message ? <p role="status">{message}</p> : null}
      {error ? <p className="form-error" role="alert">{error}</p> : null}
      {userId && token ? <form className="auth-form" onSubmit={submit}>
        <button disabled={busy} type="submit">
          {busy ? 'Please wait...' : 'Confirm email'}
        </button>
      </form> : null}
      <div className="auth-switch auth-switch-centered">
        <Link to={message ? '/profile?refreshVerification=1' : '/profile'}>
          {message ? 'Return to your profile' : 'Request another verification email from your profile'}
        </Link>
      </div>
    </section>
  )
}
