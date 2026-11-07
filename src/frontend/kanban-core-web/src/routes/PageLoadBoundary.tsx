import { Component, type ReactNode } from 'react'
import { ErrorState } from '../components/StateComponents'

type PageLoadBoundaryProps = {
  children: ReactNode
  pathname: string
}

export class PageLoadBoundary extends Component<PageLoadBoundaryProps, { hasError: boolean }> {
  state = { hasError: false }

  static getDerivedStateFromError() {
    return { hasError: true }
  }

  componentDidUpdate(previousProps: PageLoadBoundaryProps) {
    if (this.state.hasError && previousProps.pathname !== this.props.pathname) {
      this.setState({ hasError: false })
    }
  }

  render() {
    if (this.state.hasError) {
      return (
        <main className="page-panel">
          <ErrorState
            title="Unable to load page"
            message="Check your connection and reload the page to try again."
            action={<button type="button" onClick={() => window.location.reload()}>Reload page</button>}
          />
        </main>
      )
    }

    return this.props.children
  }
}
