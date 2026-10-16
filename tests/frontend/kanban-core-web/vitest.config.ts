import { fileURLToPath } from 'node:url'

const repoRoot = fileURLToPath(new URL('../../../', import.meta.url))
const appRoot = fileURLToPath(
  new URL('../../../src/frontend/kanban-core-web', import.meta.url),
)
const appSrc = fileURLToPath(
  new URL('../../../src/frontend/kanban-core-web/src', import.meta.url),
)
const testingLibraryReact = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/@testing-library/react/dist/@testing-library/react.esm.js',
    import.meta.url,
  ),
)
const jestDomVitest = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/@testing-library/jest-dom/dist/vitest.mjs',
    import.meta.url,
  ),
)
const reactRouterDom = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/react-router-dom/dist/index.mjs',
    import.meta.url,
  ),
)
const reactRouter = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/react-router/dist/development/index.mjs',
    import.meta.url,
  ),
)
const react = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/react/index.js',
    import.meta.url,
  ),
)
const reactJsxDevRuntime = fileURLToPath(
  new URL(
    '../../../src/frontend/kanban-core-web/node_modules/react/jsx-dev-runtime.js',
    import.meta.url,
  ),
)

export default {
  root: appRoot,
  define: {
    'import.meta.env.VITE_API_BASE_URL': JSON.stringify('https://localhost:7195/api'),
  },
  resolve: {
    alias: {
      '@app': appSrc,
      '@microsoft/signalr': fileURLToPath(new URL('../../../src/frontend/kanban-core-web/node_modules/@microsoft/signalr/dist/esm/index.js', import.meta.url)),
      '@testing-library/jest-dom/vitest': jestDomVitest,
      '@testing-library/react': testingLibraryReact,
      'react/jsx-dev-runtime': reactJsxDevRuntime,
      'react-router-dom': reactRouterDom,
      'react-router': reactRouter,
      react,
    },
  },
  server: {
    fs: {
      allow: [repoRoot],
    },
  },
  test: {
    css: true,
    environment: 'jsdom',
    globals: true,
    include: ['../../../tests/frontend/kanban-core-web/unit/**/*.test.{ts,tsx}'],
    setupFiles: ['../../../tests/frontend/kanban-core-web/unit/setup.ts'],
  },
}
