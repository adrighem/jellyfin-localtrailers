# Track Specification

## Overview
- Replace the single "Transcode profile" dropdown with separate container, video codec, and audio codec dropdowns (issue #3).

## Background
- The configuration has a single "Transcode profile" dropdown with values `HEVC + EAC3`, `HEVC + AC3`, and `Copy (no transcoding)`. This bundles three orthogonal choices (container, video codec, audio codec) into one enum, limiting flexibility and making the UI less clear.

## Functional Requirements
- Replace the profile dropdown with three dropdowns:
  - Container: `mkv` (default), `mp4`
  - Video codec: `h265/hevc` (default), `h264`
  - Audio codec: `eac3` (default), `ac3`, `aac`
- Map the new selections onto the existing ffmpeg transcode pipeline (encoder strings, `-c:v`/`-c:a`, container extension).
- Preserve the existing hardware acceleration behavior (NVENC/QSV/VAAPI with software fallback) for the video codec choices where applicable.
- Migrate existing saved configurations (old `TranscodeProfile` values) to the new fields without losing the user's intent (`HevcEac3` → mkv/h265/eac3, `HevcAc3` → mkv/h265/ac3, `Copy` → see open questions).

## Open Questions (resolve before implementation)
- Keep `Copy (no transcoding)` as an option (e.g., a "Copy" video codec choice or a separate toggle), or drop it?
- Which container/codec combinations are valid (e.g., EAC3 in MP4 is non-standard)? Block or warn on invalid combinations in the UI, and how should the pipeline handle them?

## Non-Functional Requirements
- Backward compatibility: existing `plugin.xml` configurations must load and be migrated, not reset.
- Validation on save must reject invalid combinations with clear per-field error messages.

## Acceptance Criteria
- The settings page shows three dropdowns (Container, Video codec, Audio codec) with the defaults above.
- Saved configurations persist and round-trip through the new fields; old profiles migrate correctly.
- The transcode pipeline produces the selected container/codecs (verified by unit tests on argument mapping and, where feasible, E2E).
- Invalid combinations are blocked or warned per the resolution of the open questions.

## Out of Scope
- Changing hardware acceleration options.
- Adding new codecs beyond h265/h264 video and eac3/ac3/aac audio.

## Dependencies
- `PluginConfiguration` (settings fields + migration), `TrailerConvertService`/ffmpeg argument mapping, `configPage.html` UI, unit tests.