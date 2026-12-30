# Track Specification

## Overview
- Mask the TMDB API key in the plugin configuration UI with a show/hide toggle (issue #4).

## Background
- The TMDB API key is shown as plain text in the plugin configuration, which is awkward for shoulder-surfing and screenshots.

## Functional Requirements
- Display the TMDB API key masked (dots/asterisks) by default in the settings page.
- Provide a show/hide toggle so the user can reveal the current value when needed.
- The key stays stored in plain text in the plugin configuration XML; this track only covers the settings UI display.

## Non-Functional Requirements
- No change to storage format, validation, or API behavior.
- Toggle must be keyboard reachable and have an accessible name.
- The masked state must not leak the key into the DOM in a way that differs from what a plain-text input would expose (the value is already present in the page for editing; masking is a display concern).

## Acceptance Criteria
- On loading the settings page, the TMDB API key field shows masked characters.
- Clicking/activating the toggle reveals the plain value; activating again re-masks it.
- Saving the form still persists the key correctly (masked display does not break save).

## Out of Scope
- Encrypting or hashing the stored key in `plugin.xml`.
- Masking other configuration fields.

## Dependencies
- `Jellyfin.Plugin.LocalTrailers/Configuration/configPage.html` only.