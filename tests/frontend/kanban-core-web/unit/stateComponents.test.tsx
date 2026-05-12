import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import {
  EmptyState,
  ErrorState,
  LoadingState,
} from '@app/components/StateComponents'

describe('shared state components', () => {
  it('renders a reusable loading state with polite live updates', () => {
    render(
      <LoadingState
        title="Loading profile"
        message="Getting the latest account details."
      />,
    )

    expect(screen.getByLabelText(/loading profile/i)).toHaveAttribute(
      'aria-live',
      'polite',
    )
    expect(
      screen.getByText(/getting the latest account details/i),
    ).toBeInTheDocument()
  })

  it('renders an empty state with an optional action', () => {
    render(
      <EmptyState
        title="No boards yet"
        message="Create a board to start organizing work."
        action={<a href="/boards/new">Create board</a>}
      />,
    )

    expect(
      screen.getByRole('heading', { name: /no boards yet/i }),
    ).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /create board/i })).toHaveAttribute(
      'href',
      '/boards/new',
    )
  })

  it('renders an error state with retry behavior', () => {
    const onRetry = vi.fn()

    render(
      <ErrorState
        title="Profile unavailable"
        message="We could not load your profile."
        onRetry={onRetry}
      />,
    )

    expect(screen.getByRole('alert')).toHaveTextContent(
      /we could not load your profile/i,
    )

    fireEvent.click(screen.getByRole('button', { name: /try again/i }))

    expect(onRetry).toHaveBeenCalledTimes(1)
  })
})
