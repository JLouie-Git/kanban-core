import { useEffect, useState, type FormEvent } from 'react'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'
import { resendRegistration, startRegistration, verifyRegistration, type RegistrationStatus } from '../../auth/authApi'
import { ApiError } from '../../lib/api'

export function RegisterPage() {
  const navigate = useNavigate()
  const { register, status } = useAuth()
  const [email, setEmail] = useState('')
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [otp, setOtp] = useState('')
  const [registration, setRegistration] = useState<RegistrationStatus | null>(null)
  const [verified, setVerified] = useState(false)
  const [errorMessage, setErrorMessage] = useState('')
  const [notice, setNotice] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])

  if (status === 'authenticated') return <Navigate to="/profile" replace />

  async function run(operation: () => Promise<void>) {
    setIsSubmitting(true)
    try {
      await operation()
      setErrorMessage('')
    } catch (error) {
      setNotice('')
      setErrorMessage(error instanceof ApiError ? error.message :
        error instanceof Error ? error.message : 'Unable to continue registration. Please try again.')
    } finally {
      setIsSubmitting(false)
    }
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (registrationExpired) return
    void run(async () => {
      if (!registration) {
        setRegistration(await startRegistration(email))
        setNotice("If this email is eligible for registration, we'll send a verification code. If no code arrives, you may already have an account. Try signing in or resetting your password.")
      } else if (!verified) {
        await verifyRegistration(registration.registrationId, otp)
        setVerified(true)
        setOtp('')
        setNotice('Email verified. Complete your account details within the next few minutes.')
      } else {
        await register({ registrationId: registration.registrationId, username, password })
        setPassword('')
        navigate('/login', { replace: true, state: { registrationComplete: true } })
      }
    })
  }

  const secondsUntilResend = registration ? Math.max(0, Math.ceil((Date.parse(registration.otpExpiresAt) - now) / 1000)) : 0
  const registrationExpired = registration !== null && !verified && Date.parse(registration.expiresAt) <= now
  let submitLabel = 'Send verification code'
  if (registration) submitLabel = 'Verify code'
  if (verified) submitLabel = 'Create account'
  if (isSubmitting) submitLabel = 'Please wait...'

  return (
    <section className="auth-card auth-panel" aria-labelledby="register-title">
      <div>
        <p className="eyebrow">KanbanCore</p>
        <h1 id="register-title">Create your account</h1>
        <p className="intro">{verified ? 'Choose your username and password.' : 'Verify your email address to get started.'}</p>
      </div>
      <form className="auth-form" onSubmit={handleSubmit} aria-busy={isSubmitting}>
        {errorMessage && <p className="form-error" role="alert">{errorMessage}</p>}
        {notice && !registrationExpired && <p role="status">{notice}</p>}
        {registrationExpired && <p role="status">This registration has expired. Select Start again to request a new code.</p>}
        {!registration && (
          <div className="auth-field">
            <label htmlFor="email">Email</label>
            <input id="email" type="email" autoComplete="email" maxLength={254} value={email} onChange={e => setEmail(e.target.value)} required />
          </div>
        )}
        {registration && !verified && (
          <div className="auth-field">
            <label htmlFor="otp">Verification code</label>
            <input id="otp" type="text" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{6}" maxLength={6} value={otp} onChange={e => setOtp(e.target.value)} required />
            <p>Enter the six-digit verification code for {email}.</p>
            {secondsUntilResend > 0 && !registrationExpired && <p>You can request another code when the resend countdown finishes.</p>}
          </div>
        )}
        {verified && (
          <>
            <div className="auth-field">
              <label htmlFor="username">Username</label>
              <input id="username" autoComplete="username" value={username} onChange={e => setUsername(e.target.value)} required />
              <p>Use 3–32 letters, numbers, hyphens, periods, or underscores.</p>
            </div>
            <div className="auth-field">
              <label htmlFor="new-password">Password</label>
              <input id="new-password" type="password" autoComplete="new-password" minLength={8} value={password} onChange={e => setPassword(e.target.value)} required />
              <p>Use at least 8 characters with uppercase, lowercase, a number, and a symbol.</p>
            </div>
          </>
        )}
        <button type="submit" disabled={isSubmitting || registrationExpired}>{submitLabel}</button>
        {registration && !verified && (
          <button type="button" disabled={isSubmitting || registrationExpired || secondsUntilResend > 0} onClick={() => void run(async () => {
            setRegistration(await resendRegistration(registration.registrationId))
            setOtp('')
            setNotice("If this request is eligible, we'll send a new code. Use the latest code you receive. If no code arrives, select Start again or try signing in.")
          })}>{secondsUntilResend > 0 ? `Resend available in ${secondsUntilResend}s` : 'Resend code'}</button>
        )}
        {registration && <button type="button" disabled={isSubmitting} onClick={() => {
          setRegistration(null)
          setVerified(false)
          setPassword('')
          setOtp('')
          setNotice('')
          setErrorMessage('')
        }}>Start again</button>}
        <p className="auth-switch">Already have an account? <Link to="/login">Sign in</Link></p>
      </form>
    </section>
  )
}
