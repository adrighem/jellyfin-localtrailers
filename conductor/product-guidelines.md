# Product Guidelines

## Voice and Tone
- All code, comments, UI strings, commits, and documentation in **English**.
- Concise, factual, operator-oriented wording (server admin audience); avoid marketing language in UI.

## Visual Identity
- Follow Jellyfin dashboard conventions: the plugin settings page is a standalone HTML page (`Configuration/configPage.html`) rendered inside the Jellyfin dashboard iframe, using Jellyfin's dashboard form styles and emerald/theme CSS variables where available.
- No custom branding beyond the plugin logo (`assets/logo.svg` / `logo.png`).

## Content Rules
- Terminology: "trailer", "local trailer", "transcode profile", "library", "run". Keep Jellyfin's own terms (Dashboard, Plugins, Repositories, Catalog).
- Config field labels mirror the REST API and settings names (`TmdbApiKey`, `PreferredLanguages`, `MaxTrailersPerItem`, `TranscodeProfile`, `HardwareAcceleration`, `EnabledLibraries`, `AutoRefreshLibrary`, `DebugMode`).
- Secrets (TMDB API key, cookie file contents) are redacted in logs and never echoed to the UI beyond the field itself.

## UX Principles
- Non-destructive by default: downloads go to a temporary buffer; files are placed atomically; existing trailers are never overwritten blindly.
- Every failure path must be observable: Jellyfin log + debug log (when `DebugMode` on) + Recent Errors panel.
- Configuration validation happens server-side on save with clear per-field error messages; UI hints explain ambiguous semantics (e.g., empty library selection = all libraries).
- Admin-only endpoints; no privilege escalation paths.
- Accessibility: form controls have labels; interactive dashboard elements are keyboard reachable.