/// <reference types="vitest/config" />
import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig(({ command }) => ({
  plugins: [react(), tailwindcss()],
  // Production builds load no .env files (FE-05, REA RA-05). Configuration comes from the runtime config.js only.
  // Our config.ts already keeps VITE_* dev-only, but dependencies can read import.meta.env dynamically
  // (Clerk Core 3: getEnvVariable(`VITE_${name}`)), and Vite then inlines the whole env object - .env.local's
  // Clerk key included - into dist/. `npm run dev` keeps loading .env.local; tests use test.env below.
  envDir: command === 'build' ? false : undefined,
  resolve: {
    alias: { '@': path.resolve(import.meta.dirname, './src') },
  },
  server: {
    port: 5173,
    strictPort: true,
    // src/index.css imports ../../../docs/design/tokens.css (one file, never copied)
    fs: { allow: [import.meta.dirname, path.resolve(import.meta.dirname, '../../docs/design')] },
  },
  build: {
    sourcemap: false, // FE-14 / RA-05: no source maps in dist/
    // Monaco (~2.8 MB) lives in the lazily loaded editor chunk; the entry chunk is ~750 kB (Clerk + Radix).
    chunkSizeWarningLimit: 3000,
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    env: { VITE_API_URL: 'http://api.test', VITE_CLERK_PUBLISHABLE_KEY: 'pk_test_placeholder' },
  },
}))
