# Security policy

## Reporting a vulnerability

Please **do not** open a public issue for security vulnerabilities or for
content that exposes private machine paths, credentials or proprietary game
data.

Use GitHub's private vulnerability reporting on this repository:

<https://github.com/hejiajun107/Oreo.Extensions.Sharp/security/advisories/new>

Include:

- affected component (SDK, generator, bridge, native ABI or a sample pack);
- version/commit and backend (NativeAOT or CoreCLR);
- a minimal reproduction and impact.

This is a preview project maintained on a best-effort basis; there is no bug
bounty program.

## Scope and trust model

- Extensions run native/managed code inside the host process. Only install
  extension packs you trust.
- The SDK validates pointer/size/version guards at the managed boundary, but it
  is not a sandbox against a malicious native pack.
- The host ABI is versioned and additive additions are reviewed; see
  [`specs/abi`](specs/abi) for the current frozen surface and compatibility
  matrix.
- Do not use this project to bypass game licensing, anti-cheat or third-party
  rights. Retail game assets are not distributed here.
