/**
 * Runtime configuration (FE-05). In Docker, `docker/40-config.sh` writes `/config.js` at container start
 * (`window.__CONFIG__`), so one image runs in every environment; `npm run dev` falls back to `VITE_*` from
 * `.env.local`. Everything here is public by design — only the publishable Clerk key, never server keys.
 * This is the only file that reads `import.meta.env`.
 */
type RuntimeConfig = Partial<Record<'API_URL' | 'CLERK_PUBLISHABLE_KEY' | 'MARKETING_URL', string>>

declare global {
  // `interface` is required for declaration merging with lib.dom's Window.
  // eslint-disable-next-line @typescript-eslint/consistent-type-definitions
  interface Window {
    __CONFIG__?: RuntimeConfig
  }
}

const runtime: RuntimeConfig = window.__CONFIG__ ?? {}

/** An unset value in config.js is written as "" by the entrypoint script; treat it as missing. */
function pick(value: string | undefined, fallback: string | undefined): string {
  return value !== undefined && value !== '' ? value : (fallback ?? '')
}

function trimSlash(url: string): string {
  return url.endsWith('/') ? url.slice(0, -1) : url
}

// The VITE_* fallback is for `npm run dev` only. Vite loads `.env.local` in production builds too, and would bake
// its values (e.g. the Clerk key) into dist/; behind `DEV` (inlined as `false`), the minifier drops them, so every
// production build takes its configuration from config.js alone (FE-05, REA check RA-05).
const devFallback = {
  apiUrl: import.meta.env.DEV ? import.meta.env.VITE_API_URL : undefined,
  clerkPublishableKey: import.meta.env.DEV ? import.meta.env.VITE_CLERK_PUBLISHABLE_KEY : undefined,
  marketingUrl: import.meta.env.DEV ? import.meta.env.VITE_MARKETING_URL : undefined,
}

export const config = {
  apiUrl: trimSlash(pick(runtime.API_URL, devFallback.apiUrl)),
  clerkPublishableKey: pick(runtime.CLERK_PUBLISHABLE_KEY, devFallback.clerkPublishableKey),
  marketingUrl: trimSlash(pick(runtime.MARKETING_URL, devFallback.marketingUrl)),
} as const

/** Vite inlines this as a literal, so dev-only branches (e.g. zustand devtools) are dropped from dist/ (FE-15). */
export const isDev = import.meta.env.DEV
