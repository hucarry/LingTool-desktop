# ToolHub frontend

Vue 3 frontend for the ToolHub Photino desktop host.

## Development

```powershell
npm ci
npm run dev
```

Unit tests and static checks:

```powershell
npm test
npm run lint
npm run build
```

## UI end-to-end tests

The Playwright suite runs the real Vite application in Chromium and injects a deterministic
in-memory implementation of the Photino `window.external` bridge. It covers adding a tool,
starting and stopping a tool terminal, Python package installation and removal, and closing the
UI while a background operation is active.

Install Chromium once, then run the suite:

```powershell
npm run install:e2e
npm run test:e2e
```

Use `npm run test:e2e:headed` when debugging UI interactions. Native window shutdown and process
cleanup remain host responsibilities and are covered by the .NET shutdown tests; the Playwright
close test protects the browser-side lifecycle from unload hangs.
