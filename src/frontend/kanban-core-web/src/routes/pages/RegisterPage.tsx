import { useState, type FormEvent } from 'react'
import {
  Link,
  Navigate,
  useLocation,
  useNavigate,
  type Location,
} from 'react-router-dom'
import { useAuth } from '../../auth/useAuth'

type RegisterLocationState = {
  from?: Location
}

export function RegisterPage() {
  const location = useLocation()
  const navigate = useNavigate()
  const { register, status } = useAuth()
  const [email, setEmail] = useState('')
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [errorMessage, setErrorMessage] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)

  const from = (location.state as RegisterLocationState | null)?.from?.pathname ?? '/profile'

  if (status === 'authenticated') {
    return <Navigate to={from} replace />
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setErrorMessage('')
    setIsSubmitting(true)

    try {
      await register({ email, username, password })
      navigate(from, { replace: true })
    } catch (error) {
      setErrorMessage(
        error instanceof Error
          ? error.message
          : 'Unable to create that account.',
      )
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <section className="page-panel auth-panel" aria-labelledby="register-title">
      <div>
        <p className="eyebrow">KanbanCore</p>
        <h1 id="register-title">Create your account</h1>
        <p className="intro">
          Start a KanbanCore workspace account with an email, username, and
          password.
        </p>
      </div>

      <form className="login-form" onSubmit={handleSubmit}>
        {errorMessage ? (
          <p className="form-error" role="alert">
            {errorMessage}
          </p>
        ) : null}

        <div className="form-field">
          <label htmlFor="email">Email</label>
          <input
            id="email"
            type="email"
            name="email"
            autoComplete="email"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            required
          />
        </div>

        <div className="form-field">
          <label htmlFor="username">Username</label>
          <input
            id="username"
            type="text"
            name="username"
            autoComplete="username"
            value={username}
            onChange={(event) => setUsername(event.target.value)}
            required
          />
        </div>

        <div className="form-field">
          <label htmlFor="new-password">Password</label>
          <input
            id="new-password"
            type="password"
            name="password"
            autoComplete="new-password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            required
          />
        </div>

        <button type="submit" disabled={isSubmitting}>
          {isSubmitting ? 'Creating account...' : 'Create account'}
        </button>

        <p className="auth-switch">
          Already have an account? <Link to="/login">Sign in</Link>
        </p>
      </form>
    </section>
  )
}
