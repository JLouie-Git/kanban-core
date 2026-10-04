import { act, fireEvent, render, screen } from '@testing-library/react'
import { Link, MemoryRouter, useLocation, useNavigate } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { PasswordRecoveryPage } from '@app/routes/pages/PasswordRecoveryPage'
import { AppRoutes } from '@app/routes/AppRoutes'

vi.mock('@app/auth/useAuth', () => ({
  useAuth: () => ({ clearLocalSession: vi.fn(), getSessionGeneration: () => 0 }),
}))

afterEach(() => vi.unstubAllGlobals())

function RecoveryLocation() {
  const location = useLocation()
  const navigate = useNavigate()
  return <>
    <output data-testid="recovery-location">{location.pathname + location.search + location.hash}</output>
    <button onClick={() => navigate(-1)}>Go back</button>
  </>
}

it('removes reset credentials immediately and replaces the secret-bearing history entry', () => {
  render(<MemoryRouter initialEntries={['/forgot-password', '/reset-password#userId=user&token=secret']} initialIndex={1}>
    <RecoveryLocation />
    <AppRoutes />
  </MemoryRouter>)
  expect(screen.getByTestId('recovery-location')).toHaveTextContent(/^\/reset-password$/)
  expect(screen.getByLabelText('New password')).toBeInTheDocument()
  fireEvent.click(screen.getByRole('button', { name: 'Go back' }))
  expect(screen.getByTestId('recovery-location')).toHaveTextContent(/^\/forgot-password$/)
})

it('rejects and immediately removes legacy query-string reset credentials', () => {
  render(<MemoryRouter initialEntries={['/reset-password?userId=user&token=secret']}>
    <RecoveryLocation />
    <PasswordRecoveryPage reset />
  </MemoryRouter>)
  expect(screen.getByTestId('recovery-location')).toHaveTextContent(/^\/reset-password$/)
  expect(screen.getByRole('alert')).toHaveTextContent('This reset link is incomplete')
  expect(screen.queryByLabelText('New password')).not.toBeInTheDocument()
})

it('shows a fresh reset form after navigating from a successful recovery request', async () => {
  const fetcher = vi.fn()
    .mockResolvedValueOnce(new Response(JSON.stringify({ message: 'If an eligible account exists, a password reset link has been sent.' }),
      { headers: { 'content-type': 'application/json' } }))
    .mockResolvedValueOnce(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/forgot-password']}>
    <Link to="/reset-password#userId=user&token=a%2Bb%2Fc%3D">Open recovery link</Link>
    <AppRoutes />
  </MemoryRouter>)
  fireEvent.change(screen.getByLabelText('Email address'), { target: { value: 'user@example.test' } })
  fireEvent.click(screen.getByRole('button', { name: 'Send reset link' }))
  expect(await screen.findByRole('status')).toHaveTextContent('If an eligible account exists')
  fireEvent.click(screen.getByRole('link', { name: 'Open recovery link' }))
  expect(screen.queryByRole('status')).not.toBeInTheDocument()
  for (const label of ['New password', 'Confirm password'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(await screen.findByRole('status')).toHaveTextContent('Your password has been reset')
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({ userId: 'user', token: 'a+b/c=', newPassword: 'Recovered123!' })
  fireEvent.click(screen.getByRole('link', { name: 'Request a new reset link' }))
  expect(screen.queryByRole('status')).not.toBeInTheDocument()
  expect(screen.getByLabelText('Email address')).toHaveValue('')
})

it('submits an email and displays the generic response', async () => {
  const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify({ message: 'If an eligible account exists, a password reset link has been sent.' }),
    { headers: { 'content-type': 'application/json' } }))
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter><PasswordRecoveryPage /></MemoryRouter>)
  fireEvent.change(screen.getByLabelText('Email address'), { target: { value: 'user@example.test' } })
  fireEvent.click(screen.getByRole('button', { name: 'Send reset link' }))
  expect(await screen.findByRole('status')).toHaveTextContent('If an eligible account exists')
  expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({ email: 'user@example.test' })
})

it('shows a fresh form when a different reset link opens after completion', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 204 })))
  render(<MemoryRouter initialEntries={['/reset-password#userId=first&token=first']}>
    <Link to="/reset-password#userId=second&token=second">Open another reset link</Link>
    <AppRoutes />
  </MemoryRouter>)
  for (const label of ['New password', 'Confirm password'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(await screen.findByRole('status')).toHaveTextContent('Your password has been reset')
  fireEvent.click(screen.getByRole('link', { name: 'Open another reset link' }))
  expect(screen.queryByRole('status')).not.toBeInTheDocument()
  expect(screen.getByLabelText('New password')).toHaveValue('')
  expect(screen.getByLabelText('Confirm password')).toHaveValue('')
  expect(screen.getByRole('button', { name: 'Reset password' })).toBeEnabled()
})

it('ignores a pending reset response after another link opens', async () => {
  let completeReset!: (response: Response) => void
  const pendingReset = new Promise<Response>(resolve => { completeReset = resolve })
  const fetcher = vi.fn().mockReturnValueOnce(pendingReset)
    .mockResolvedValueOnce(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/reset-password#userId=first&token=first']}>
    <Link to="/reset-password#userId=second&token=second">Open another reset link</Link>
    <AppRoutes />
  </MemoryRouter>)
  for (const label of ['New password', 'Confirm password'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  fireEvent.click(screen.getByRole('link', { name: 'Open another reset link' }))
  await act(async () => { completeReset(new Response(null, { status: 204 })) })
  expect(screen.queryByRole('status')).not.toBeInTheDocument()
  expect(screen.getByLabelText('New password')).toHaveValue('')
  for (const label of ['New password', 'Confirm password'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'SecondPassword123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(await screen.findByRole('status')).toHaveTextContent('Your password has been reset')
  expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual({ userId: 'second', token: 'second', newPassword: 'SecondPassword123!' })
})

it('requires matching passwords and preserves the decoded reset token', async () => {
  const fetcher = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/reset-password#userId=user&token=a%2Bb%2Fc%3D']}><PasswordRecoveryPage reset /></MemoryRouter>)
  fireEvent.change(screen.getByLabelText('New password'), { target: { value: 'Recovered123!' } })
  fireEvent.change(screen.getByLabelText('Confirm password'), { target: { value: 'Different123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(screen.getByRole('alert')).toHaveTextContent('Passwords must match')
  expect(fetcher).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText('Confirm password'), { target: { value: 'Recovered123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(await screen.findByRole('status')).toHaveTextContent('Your password has been reset')
  expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({ userId: 'user', token: 'a+b/c=', newPassword: 'Recovered123!' })
  expect(screen.queryByLabelText('New password')).not.toBeInTheDocument()
})

it('displays invalid or expired token errors', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ error: 'Invalid or expired password reset link.' }),
    { status: 400, headers: { 'content-type': 'application/json' } })))
  render(<MemoryRouter initialEntries={['/reset-password#userId=user&token=expired']}><PasswordRecoveryPage reset /></MemoryRouter>)
  for (const label of ['New password', 'Confirm password'])
    fireEvent.change(screen.getByLabelText(label), { target: { value: 'Recovered123!' } })
  fireEvent.click(screen.getByRole('button', { name: 'Reset password' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('Invalid or expired')
})
