import { fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, useLocation } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { VerifyEmailPage } from '@app/routes/pages/VerifyEmailPage'
import { clearAuthSession, saveAuthSession } from '@app/auth/authStorage'

beforeEach(() => saveAuthSession({ token: 'signed-in-token', expiresAt: '2099-01-01T00:00:00Z', user: null }))
afterEach(() => {
  clearAuthSession()
  vi.unstubAllGlobals()
})

function LocationProbe() {
  const location = useLocation()
  return <output data-testid="location">{location.pathname + location.search + location.hash}</output>
}

it('removes verification credentials from the URL before submission', () => {
  render(<MemoryRouter initialEntries={['/verify-email#userId=user&token=secret']}>
    <VerifyEmailPage /><LocationProbe />
  </MemoryRouter>)
  expect(screen.getByTestId('location')).toHaveTextContent(/^\/verify-email$/)
  expect(screen.getByRole('button', { name: 'Confirm email' })).toBeInTheDocument()
})

it('clears legacy query links and requires a new verification email', () => {
  render(<MemoryRouter initialEntries={['/verify-email?userId=user&token=secret']}>
    <VerifyEmailPage /><LocationProbe />
  </MemoryRouter>)
  expect(screen.getByTestId('location')).toHaveTextContent(/^\/verify-email$/)
  expect(screen.queryByRole('button', { name: 'Confirm email' })).not.toBeInTheDocument()
})

it('directs requests to the signed-in profile', async () => {
  const fetcher = vi.fn()
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter><VerifyEmailPage /></MemoryRouter>)
  expect(screen.queryByLabelText('Account email')).not.toBeInTheDocument()
  expect(screen.getByRole('link', { name: /from your profile/ })).toHaveAttribute('href', '/profile')
  expect(fetcher).not.toHaveBeenCalled()
})

it('confirms only on submission and preserves encoded token characters', async () => {
  const fetcher = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetcher)
  render(<MemoryRouter initialEntries={['/verify-email#userId=user&token=a%2Bb%2Fc%3D']}><VerifyEmailPage /></MemoryRouter>)
  expect(fetcher).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Confirm email' }))
  expect(await screen.findByRole('status')).toHaveTextContent('Your email address is verified')
  expect(new URL(String(fetcher.mock.calls[0][0]), 'https://app.example.test').pathname).toBe('/api/auth/confirm-email')
  expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({ userId: 'user', token: 'a+b/c=' })
  expect(fetcher.mock.calls[0][1].headers.get('authorization')).toBe('Bearer signed-in-token')
  expect(screen.getByRole('link', { name: 'Return to your profile' })).toHaveAttribute('href', '/profile?refreshVerification=1')
})

it('shows a failed confirmation and offers resend', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ error: 'Invalid or expired verification link.' }),
    { status: 400, headers: { 'content-type': 'application/json' } })))
  render(<MemoryRouter initialEntries={['/verify-email#userId=user&token=expired']}><VerifyEmailPage /></MemoryRouter>)
  fireEvent.click(screen.getByRole('button', { name: 'Confirm email' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('Invalid or expired')
  expect(screen.getByRole('link', { name: /Request another verification email/ })).toHaveAttribute('href', '/profile')
})
