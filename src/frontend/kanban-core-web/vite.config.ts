import { defineConfig } from "vite";

export default defineConfig({
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      "/api": "http://localhost:5102",
      "/auth": "http://localhost:5102",
      "/me": "http://localhost:5102",
      "/admin": "http://localhost:5102"
    }
  }
});
