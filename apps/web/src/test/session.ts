/** Mutable session state read by the `@/lib/auth` mock in setup.ts (`loaded: false` = Clerk still loading). Reset after each test. */
export const session = { signedIn: false, loaded: true }
