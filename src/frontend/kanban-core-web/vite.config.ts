import { existsSync, readFileSync } from 'node:fs'
import type { ServerOptions } from 'node:https'
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig(({ command, isPreview }) => {
  let https: ServerOptions | undefined
  if (command === 'serve' && !isPreview) {
    const certificatePath = new URL('./.certs/localhost.pem', import.meta.url)
    const keyPath = new URL('./.certs/localhost.key', import.meta.url)
    if (!existsSync(certificatePath) || !existsSync(keyPath)) {
      throw new Error('HTTPS certificate files are missing. Follow Development Setup in docs/frontend/README.md to export the .NET development certificate.')
    }
    https = { cert: readFileSync(certificatePath), key: readFileSync(keyPath) }
  }

  return {
    plugins: [react()],
    server: {
      https,
      port: 5173,
      strictPort: true,
      fs: {
        // Preserve Vite's default restrictions and also block the exported private key.
        deny: ['.env', '.env.*', '*.{crt,pem}', '**/.git/**', '**/.certs/**'],
      },
      proxy: {
        '/api': {
          target: 'http://localhost:5102',
          changeOrigin: true,
          ws: true,
        },
      },
    },
  }
})
