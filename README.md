[![Banner](docs/images/banner.png)](https://hokichi.github.io/Hitbench/)

A hitsounding workstation for osu! mappers.

Build a hitsound arrangement from scratch or import an existing osu! difficulty. Layer samples on the timeline, bring MIDI into the piano roll, and slow down tricky passages without changing pitch. Export a hitsound difficulty and its generated samples.

![Hitbench workstation with waveform, sample tracks, and control points](docs/images/workstation.png)

[User guide](https://hokichi.github.io/Hitbench/documentation.html) · [Getting started](#getting-started) · [Features](#features) · [Keyboard shortcuts](#keyboard-shortcuts) · [Building from source](#building-from-source) · [Changelog](#changelog) · [Feedback](#feedback)

## Getting started

1. Download the Windows x64 ZIP from [Releases](https://github.com/Hokichi/Hitbench/releases).
2. Extract it into a writable folder and launch `Hitbench.exe`. Release packages include the .NET runtime.
3. Locate your osu! installation or mapsets folder.
4. Select a mapset, choose **Create a new project**, and enter a project name.
5. Import the mapset samples you want. Press **F2**, open a sample’s menu and choose **Create track**.
6. Press **2** for Draw and click the track grid to place hits. Press **Space** to listen.

Already have an arrangement? Start with [beatmap import](#beatmap-import) or [MIDI import](#instrumental-arrangement). For a walkthrough, follow [Your first project](https://hokichi.github.io/Hitbench/documentation.html#first-project).

Projects save automatically as you work. Project files live in the `projects` folder beside the application.

![Mapset browser and project history](docs/images/home.png)

## Features

- [Beatmap import](#beatmap-import)
- [Timeline editing](#timeline-editing)
- [Tracks and organization](#tracks-and-organization)
- [Instrumental arrangement](#instrumental-arrangement)
- [Sample management](#sample-management)
- [Default hitsounds and hitnormal configuration](#default-hitsounds-and-hitnormal-configuration)
- [Control points and volume ramps](#control-points-and-volume-ramps)
- [Playback and navigation](#playback-and-navigation)
- [Beatmap export](#beatmap-export)
- [Projects and appearance](#projects-and-appearance)

### Beatmap import

Choose **Actions → Import Beatmap** and open a difficulty’s `.osu` file. Each row shows a sample and its placement count. Keep the sounds you want checked, then choose **Import** to add their tracks at the original timestamps.

![Import Beatmap showing selected sample files and placement counts](docs/images/beatmap-import.png)

Mixed sounds stay together as one recording. To copy audio files without importing placements, use **Actions → Import mapset samples**.

### Timeline editing

- Switch between **Select** mode to select and move nodes and **Draw** mode to place them.
- Adjust beat subdivision to control snapping.
- Zoom in for precise placement or out to view longer sections.
- Use **Actions → Resnap** to align existing samples, control points, and instrumental notes to the current subdivision.
- In **Select**, right-drag across the waveform to select sample nodes across tracks. Check the count as you drag. Release to keep the selection or choose **Deselect All** to clear it.
- Copy a pattern with **Ctrl+C**, choose a destination track, move the marker and press **Ctrl+V**. The first hit snaps to the nearest grid position. The others retain their spacing, including off-grid timing and gaps between tracks.
- Undo and redo across the timeline and piano roll. Project history includes imports, track edits, control points, sample changes, key mappings and skin changes.

![Waveform selection spanning multiple tracks with 15 nodes selected](docs/images/waveform-selection.png)

### Tracks and organization

- Add sample tracks for individual sounds or instrumental tracks for pitched parts.
- Right-click a track header to open **Config Track**. Change the sound under **Sample** or rename and recolor the track under **Appearance**.
- Reorder and collapse tracks to keep larger arrangements readable.
- Organize sample files into folders.
- Adjust track volume and use mute or solo controls to audition parts against the song.

![Expanded tracks with volume, mute, and solo controls](docs/images/tracks.png)

### Instrumental arrangement

Choose **Actions → Import MIDI** to load a `.mid` or `.midi` file. Select and name source tracks, review timing and exclusions, then confirm the import. Keep the original timing, snap to the grid or fit the notes to the project BPM. Map the imported pitches to recordings to hear them.

![MIDI import timing choices for a 100 BPM source and 130 BPM project](docs/images/midi-import.png)

- Map audio samples to musical keys from **C1 through B9** using **Keys Mapping**.
- Choose **Load Samples Folder** for note-named files such as `C4.wav`. If files compete for a key, [review the current and incoming mappings](https://hokichi.github.io/Hitbench/documentation.html#key-mapping) before applying them.
- Place and move notes against the beat grid.
- Preview instrumental notes alongside sample tracks and the song.
- Use keyboard navigation to select keys, place notes, and adjust their positions.

![Expanded instrumental piano roll with a descending note pattern](docs/images/instrumental.png)

![Keys Mapping keyboard for assigning samples to musical notes](docs/images/key-mapping.png)

### Sample management

- Import **WAV**, **OGG**, and **MP3** files.
- Drag audio files into the workstation.
- Preview sounds in Manage Samples, the sample folder picker and Config Hitnormal.
- Save frequently used sounds to **Saved Samples** and import them into other projects.
- Import samples from the source mapset, with duplicate handling when files already exist.
- Refresh project samples after editing or replacing audio files externally.
- Drag a managed sample into the track list to create a track with that sound assigned.

When you create a project, Hitbench offers available mapset samples for you to select and import.

![Sample manager showing skin hitsounds and waveform previews](docs/images/samples.png)

### Default hitsounds and hitnormal configuration

- Use default hitsound tracks with sample sources resolved from your configured skin.
- Browse project samples and skin samples in separate expandable groups.
- Configure project hitnormal samples through **Actions → Config Hitnormal**.
- Carry your default-sample and hitnormal choices into export.

![Hitnormal configuration for Normal, Soft, and Drum sample sets](docs/images/hitnormal.png)

### Control points and volume ramps

- Add control points to change volume and sample set at specific positions.
- Move control points along the timeline.
- Create volume ramps for gradual transitions.
- Preview volume changes during playback, including their effect on sample tails.
- Export control-point and ramp behavior with the arrangement.

![Control point volume and sample-set editor](docs/images/control-points.png)

### Playback and navigation

- Seek from the waveform overview in the header or the detailed timeline.
- Choose **0.25×**, **0.5×**, **0.75×** or **1.0×** playback. Pitch and exported timing stay unchanged.
- Follow the playback marker automatically.
- Switch between a moving marker and a centered marker with scrolling tracks.
- Navigate static-marker playback using wheel and drag gestures.
- Retain the project's marker mode when reopening it.

![Active playback with centered marker and scrolling waveform and tracks](docs/images/playback.png)

### Beatmap export

Choose **Export** in the toolbar to configure the following options.

- The exported difficulty name.
- The starting sample index.
- Separate formats for individual and mixed samples: **OGG**, **WAV**, or **MP3**.
- The output destination.
- Whether to open the output folder after export.

Choose **Project** to write output into the project's `Export` folder, or **Beatmap** to write into the source mapset folder.

**Overwrite everything** replaces the entire Project export folder. Leave it unchecked unless you intend to replace all its contents. This choice and **Show files after export** carry across projects until you exit Hitbench.

The exporter combines overlapping sounds where needed and reuses samples to reduce generated assets. Export progress is shown while processing, and the operation can be canceled.

![Export settings for difficulty name, sample formats, and destination](docs/images/export.png)

### Projects and appearance

- Browse and search mapsets and existing projects from the home screen.
- Keep separate hitsounding projects for the same mapset.
- Save arrangement changes automatically.
- Open project and beatmap folders directly from the workstation.
- Switch between light and dark themes.

![Mapset browser and project list in the light theme](docs/images/appearance.png)

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Space` | Play or pause |
| `Shift+Space` | Stop |
| `1` / `2` | Select / Draw mode |
| `Ctrl+Z` / `Ctrl+Y` | Undo / Redo |
| `Ctrl+N` | Add sample track |
| `Ctrl+Shift+N` | Add instrumental track |
| `F2` | Manage samples |
| `F4` | Collapse or expand all tracks |
| `F5` | Refresh samples |
| `F6` | Add control point |
| `F` | Toggle following the playback marker |
| `Ctrl+PageUp` / `Ctrl+PageDown` | Go to the previous / next control point |
| `F7` then `Left` / `Right` | Focus playback speed and change it |
| `F8` | Switch playback marker mode |
| Right-drag on waveform | Select a passage across sample tracks in Select mode |
| `Ctrl+C` / `Ctrl+V` | Copy / paste a pattern |
| `Ctrl` + mouse wheel | Zoom the timeline |
| `Ctrl+Shift+Enter` | Expand or collapse the piano roll |

See the [keyboard and mouse reference](https://hokichi.github.io/Hitbench/documentation.html#shortcuts) for more controls.

## Building from source

On Windows, install the .NET 10 SDK and run these commands from the repository root.

```powershell
Set-Location Hitbench
dotnet build -c Release
dotnet run -c Release --no-build
```

The Release build is in `Hitbench/bin/Release/net10.0-windows/`.

## Changelog

### 1.0.2-official

- Expanded undo and redo to cover track changes, MIDI imports, timing edits, sample management, key mappings, and skin changes. The timeline and piano roll share one undo history.
- Added sample previews to the folder picker and Config Hitnormal.
- Improved key mapping imports and conflict handling.
- Improved sample reuse during export and added session-level memory for export options.
- Added osu! beatmap import for bringing hitsounds and samples into the workstation.
- Added pitch-preserving playback speed controls.
- Added live node selection by right-dragging across the waveform in Select mode, with a selection count and a Deselect All button.
- Improved node copy and paste to preserve spacing and off-grid timing.
- Switched workstation errors to non-blocking toasts and kept keyboard focus in place when clicking segmented controls.

### 1.0.1-official

- Replaced the playback slider with a waveform overview for seeking and navigating between control points.
- Added a three-step MIDI import wizard with source-track selection.
- Added automatic resnapping and sample set transitions in automation zones.
- Added inline sample renaming and updated the sample manager and configuration dialogs.

### 1.0.0-official

- Added MIDI import for instrumental tracks with timing options and support for notes outside the audio bounds.
- Updated the workstation layout and sample workflows.
- Redesigned hitnormal sample assignment.

### 0.0.4-beta

- Added centered playback marker mode with scrolling timeline content.
- Added wheel and drag navigation for static-marker playback.
- Saved playback marker mode per project.
- Improved timeline rendering during playback.
- Added undo and redo buttons to the workstation toolbar.
- Added project hitnormal sample configuration.
- Improved export sample reuse optimization.

### 0.0.3-bugfix

- Improved the sample manager's empty-state and waveform handling.
- Fixed handling of missing osu! configuration and skin folders when loading default samples.
- Fixed in-app update staging for single-file builds.

### 0.0.3-beta

- Added mapset sample imports and duplicate replacement controls.
- Added skin-backed default hitsound tracks.
- Grouped project and skin samples in the sample manager.
- Improved playback scrubbing with drag capture and edge scrolling.
- Improved handling of native default samples and mixed samples during export.
- Fixed the exported beatmap template.

### 0.0.2-beta

- Added editable volume ramps and connected control-point automation zones.
- Applied continuous volume changes to sample tails during playback.
- Improved export handling for volume envelopes and sample reuse.
- Added release channels and in-app updates.

### 0.0.1-hotfix

- Added manual mapset scanning and improved scan feedback.
- Refined the workstation toolbar and piano roll expansion.

### 0.0.1-beta

- Initial beta release.

## Feedback

Report bugs and suggest improvements through [GitHub Issues](https://github.com/Hokichi/Hitbench/issues).
