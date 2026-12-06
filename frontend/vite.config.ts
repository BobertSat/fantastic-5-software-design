/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// In development the browser only talks to Vite; Vite forwards /api to the local API (launchSettings "http"
// profile), so no CORS setup is needed locally. Override with VITE_API_PROXY if your API runs elsewhere.
const apiTarget = process.env.VITE_API_PROXY ?? 'http://localhost:5000';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // secure: false accepts the local .NET development certificate when the API runs with the "https" profile
    // (VITE_API_PROXY=https://localhost:5001). Only the local dev server uses this.
    proxy: { '/api': { target: apiTarget, changeOrigin: true, secure: false } },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    coverage: {
      provider: 'v8',
      include: ['src/**/*.{ts,tsx}'],
      exclude: ['src/main.tsx', 'src/test/**', 'src/**/*.test.{ts,tsx}'],
      // Team rule: at least 70% coverage.
      thresholds: { lines: 70, functions: 70, branches: 70, statements: 70 },
    },
  },
});
