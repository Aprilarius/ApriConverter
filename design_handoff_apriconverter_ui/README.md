# Handoff: ApriConverter Desktop UI (Windows)

## Overview
UI mockups for ApriConverter, a Windows desktop video/audio/image/GIF converter. Covers the full core flow: empty drop state, file queue with output settings, batch conversion progress, an output-settings/format picker dialog, app settings, and conversion history. Built on the **Modernist** design system (flat, architectural, Archivo type, single red accent, zero corner radius, strong 2px rules).

## About the Design Files
The files in this bundle are **design references built in HTML** (`ApriConverter_reference.html`) — a prototype showing intended look, layout and states, not production code to copy directly. Your task is to **recreate this design in the target app's real environment** (WPF/WinUI/Electron/whatever the codebase already uses) using its existing patterns and libraries — or choose the most appropriate framework if none exists yet. Do not ship the HTML file itself.

Open `ApriConverter_reference.html` directly in a browser to see all 6 screens; a row of buttons above the app window switches between them (that switcher is a mockup-review aid only — it is not part of the product UI).

## Fidelity
**High-fidelity.** Colors, type, spacing and component states are final per the Modernist tokens in `modernist-styles.css`. Copy is representative sample content (filenames, sizes, dates) — replace with real data bindings.

## Design system reference
`modernist-styles.css` (tokens + component CSS) and `modernist-design-system-guide.md` (the written guide) are included. Key tokens:

- Background `--color-bg` `#f3f2f2`, surface `--color-surface` `#eae9e9`, text `--color-text` `#201e1d`, accent `--color-accent` `#ec3013`.
- Neutral ramp 100→900: `#f8f4f4, #eae7e7, #d7d3d3, #bab6b6, #9b9797, #7d7979, #605d5d, #444141, #2d2b2b`.
- Accent ramp 100→900: `#fff2ef, #ffe0d9, #ffc4b8, #ff9783, #ff563c, #dd2b0f, #ae1800, #7c1405, #4d170e`.
- Divider: `color-mix(in srgb, #201e1d 40%, transparent)` — a 2px rule, used between all major sections.
- Font: Archivo for both heading (`weight 800`) and body (`weight 400`). Body base size 15px/1.55.
- Spacing scale: 4, 8, 12, 16, 24, 32px (`--space-1/2/3/4/6/8`).
- Radius: **0px everywhere** — never round a corner.
- Shadows: `--shadow-sm/md/lg`, soft ink-tinted (`color-mix` with `#2d2b2b`).

## Window chrome
- Custom title bar, 40px tall, background `var(--color-text)` (`#201e1d`), white/`--color-neutral-100` label text, 800-weight Archivo, 13px, app glyph (diamond outline) in `--color-accent-400`.
- Right-aligned minimize/maximize/close controls, 32×28px hit targets, hover tint `rgba(255,255,255,0.12)`; close hovers to `--color-accent-600` with white icon.
- Whole app window: 1360px wide (max-width 100%), `--shadow-lg`, square corners, sits on a neutral-300 desktop backdrop.

## Layout shell (all screens)
- Left sidebar, 212px fixed, background `--color-surface`, 2px right border in `--color-divider`.
- Sidebar nav: 3 flush-left rows — **Convert** (compass/refresh icon), **History** (clock icon), **Settings** (gear icon). Each row: icon (16px) + label (13px, Archivo 600), 10px gap, 10×16px padding.
- Active row: background `--color-accent-100`, text `--color-accent-700`. Inactive: `--color-text` on transparent. No left-border accent stripe — the fill itself carries the state (per system's "don't decorate" rule).
- Bottom of sidebar: version tag (`tag tag-outline`, "v2.4.0").
- Main content area: flex:1, padding 40–48px, background `--color-bg` (except the dark progress screen — see below).

## Screens / Views

### 1 — Empty state (Convert, no files)
- **Purpose**: first-run / no files queued yet.
- H1 "Convert" (26px) + muted subhead "Drop files in, pick an output, and go."
- Large dropzone filling remaining height: 2px dashed `--color-divider` border, centered content — upload-cloud icon (40px, accent stroke), heading "Drag & drop media here" (19px, Archivo 800), muted caption "Video, audio, image and GIF files" (13px).
- Primary button "Browse files" (with trailing arrow icon) below the caption.
- Row of neutral tags below listing supported extensions: MP4, MOV, MKV, MP3, WAV, FLAC, JPG, PNG, WEBP, GIF.

### 2 — File queue (Convert, files loaded)
- H1 "Convert" + muted "N files queued" count.
- Top-right: secondary button "Output settings" (gear icon) — opens the modal in screen 4.
- Table-like list, 2px top divider, column header row (11px uppercase, 55% opacity): File / Size / Output / Preset / (actions).
- Each row (`grid-template-columns: 1fr 90px 130px 90px 32px`, 12px vertical padding, 1px bottom divider):
  - File icon (document, neutral-600) + filename (13.5px, weight 600, truncates with ellipsis).
  - Size, muted 13px.
  - Source extension tag (`tag tag-neutral`) → chevron-right → target extension tag (`tag tag-accent`).
  - Preset name, muted 12.5px.
  - Ghost icon-button (×) to remove the row; hover tints accent-100/accent-700.
- Sample rows: vacation-clip.mov→MP4 842MB, podcast-ep14.wav→MP3 210MB, screen-recording.mkv→MP4 1.2GB, product-demo.avi→MP4 640MB, birthday-clip.mov→GIF 95MB, cover-art.png→WEBP 4MB.
- Footer bar (2px top divider): left side shows a "GPU acceleration on" indicator (bolt icon, accent-700 text); right side has "Add more" (secondary) and "Convert all" (primary, arrow icon) buttons.

### 3 — Batch conversion progress (dark variant)
- This is the one screen shown in **dark mode**: background `--color-neutral-900` (`#2d2b2b`), text `--color-neutral-100` (`#f8f4f4`), dividers become `color-mix(in srgb, #f8f4f4 18%, transparent)`.
- H1 "Converting…" + status line "3 of 6 files complete · 4.1x realtime · GPU accelerated" (neutral-400).
- Overall progress bar: 6px track (`--color-neutral-800`), accent fill, full width, sits above the file list.
- Per-file rows (`grid-template-columns: 1fr 90px 150px 32px`): filename + "→ target format" (11px, neutral-500) above a thin 4px progress bar (`--color-neutral-800` track); size (neutral-400); status label right-aligned — "Done" in accent-400, "NN%" in neutral-100 while converting, "Queued" in neutral-500 while waiting.
- Sample states: 2 done (100%), 2 converting (67%, 22%), 2 queued (0%).
- Footer: "Pause all" (secondary, outlined on dark) and "Finish & view history" (primary) right-aligned.

### 4 — Output settings / format picker (modal)
- Rendered as a `.dialog-backdrop` + `.dialog` overlay on top of Screen 2 (queue stays visible dimmed behind it).
- Dialog width 520px, dialog title "Output settings".
- Field 1 — "Output format": `.seg` segmented control, 4 options MP4/MKV/WEBM/MOV, MP4 selected.
- Field 2 — "Quality preset": 2×2 grid of small cards (`card elev-sm`), each with a title + muted meta line: "YouTube 1080p — 8 Mbps · H.264" (selected, 2px accent border), "Mobile / small — 2 Mbps · 720p", "Instagram Story — 1080×1920 · 9:16", "Custom — Set your own bitrate".
- Field 3 — "Save to": read-only path input + "Browse" secondary button.
- Actions: "Cancel" (secondary) / "Apply" (primary), both closing back to Screen 2.

### 5 — Settings / preferences
- H1 "Settings".
- Section "General" (h6, accent-700 label): default output folder (input + Browse button), "Appearance" seg control (Light/Dark/System, Light selected). Followed by a `.hr` (2px rule).
- Section "Performance": two toggle rows (label + 12.5px muted description on the left, `.seg` On/Off or count control on the right) — "GPU acceleration" (On/Off, On selected), "Simultaneous conversions" (1/2/4, 2 selected). Then another `.hr`.
- Section "Behavior": two more toggle rows — "Delete originals after conversion" (On/Off, Off selected), "Notify when a batch finishes" (On/Off, On selected).
- Footer: app version/OS caption (left, muted) + "Save changes" primary button (right), above a 2px top divider.
- Toggle-row pattern: `justify-content: space-between`, 12px vertical padding, 1px bottom divider between rows within a section.

### 6 — History
- H1 "History" + right-aligned search input ("Search conversions…", 220px).
- `.table` with columns: File / Converted to / Size / Status / Finished / (open-folder icon action).
- Status uses `tag tag-accent` for "Done" and `tag tag-outline` for "Failed".
- 7 sample rows spanning today/yesterday/Monday with mixed video/audio/image conversions and one failure (meme-source.mov → GIF).

## Interactions & Behavior
- Sidebar Convert/History/Settings rows navigate between the three top-level sections (Convert defaults to whichever sub-state — empty vs queue vs progress — the app is in).
- "Browse files" (empty state) → queue screen once files are added.
- "Output settings" button (queue screen) opens the format-picker dialog; Cancel/Apply both return to the queue screen (Apply should persist the chosen format/preset/destination).
- "Convert all" → transitions queue into the progress screen and begins per-file conversion.
- Per-file remove (×) deletes a row from the queue (not wired in the mock beyond hover state).
- Progress screen updates per-file progress bars and the overall bar live; "Finish & view history" routes to History once all files complete.
- Row/segment/radio hover, active and `:focus-visible` states all come from the Modernist stylesheet (accent-tinted) — don't override with browser defaults.
- Format-picker quality cards are single-select; the selected card gets the 2px accent border (swap `border` on click, not a checkbox).

## State Management
Suggested state shape:
- `queue: [{ id, name, sizeBytes, sourceExt, targetFormat, presetId, status: 'queued'|'converting'|'done'|'failed', progress: 0-100 }]`
- `activeSection: 'convert' | 'history' | 'settings'`
- `convertSubview: 'empty' | 'queue' | 'progress'` (derived from whether `queue.length` and whether any item is converting)
- `outputSettingsOpen: boolean`, `outputSettings: { format, presetId, destinationPath }`
- `history: [{ id, name, targetLabel, sizeBytes, status: 'done'|'failed', finishedAt }]`
- `settings: { theme, gpuAcceleration, concurrency, deleteOriginals, notifyOnFinish, defaultOutputFolder, defaultAppearance }`
- Real per-file progress should come from the OS conversion process (e.g. ffmpeg progress parsing), pushed into `queue[i].progress`.

## Assets
- Icons: [Lucide](https://lucide.dev) icon set, inline SVG, 14–16px, `stroke-width:2`, `currentColor`/token colors. Icons used: refresh-cw (Convert/app glyph), history/clock, settings gear, upload-cloud, arrow-right, chevron-right, x (remove/close), file, zap (GPU), folder.
- No photography or raster assets used in this UI.

## Files
- `ApriConverter_reference.html` — the full interactive HTML reference (all 6 screens, screen switcher for review only).
- `modernist-styles.css` — the Modernist design-system tokens and component CSS this design is built from.
- `modernist-design-system-guide.md` — the written design-system guide (do/don't rules, component index).
