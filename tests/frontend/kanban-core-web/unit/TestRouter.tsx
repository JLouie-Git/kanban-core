import { useState, type ReactNode } from 'react'
import { createMemoryRouter, RouterProvider, type InitialEntry } from 'react-router-dom'

export function TestRouter({ children, initialEntries }: { children: ReactNode; initialEntries: InitialEntry[] }) {
  const [router] = useState(() => createMemoryRouter(
    [{ path: '*', element: children }],
    { initialEntries },
  ))
  return <RouterProvider router={router} />
}
