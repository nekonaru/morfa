# Changelog

What changed in each version of Morfa. Newest version on top.

## v2.4.1

A small polish release for the Home screen: the stats line and filters breathe, and the Recent conversions heading is no longer squeezed.

## Improvements

- **Readable Home stats.** Each number stays grouped with its label and the numbers are semi-bold, so the dashboard line wraps as whole pairs instead of words running together.
- **Roomier filters.** The four history filters now sit in a 2 by 2 grid with full-width fields, so their placeholders are never cut off.

## Bug fixes

- **The Recent conversions heading keeps its words.** Clear, Export JSON and Export CSV move to their own row instead of clipping the title in the narrow side column.

## v2.4.0

Fresh look: glassy, translucent donut slices with a soft accent glow, a clearer light/dark palette, larger touch targets, and smoother springs across the app.

## New features

- **Glassy donut.** Slices are translucent so the desktop shows through, with a soft accent halo behind the hovered slice.

## Improvements

- **Clearer palette.** Light uses an off-white page and slate text; dark uses a deep navy page and a brighter accent.
- **Bigger targets.** Corner radius and touch targets grown for easier tapping.
- **Smoother motion.** Donut open/close springs and hover emphasis feel snappier.
- **Consistent card motion.** Cards and panels lift a little on hover, with an accent-tinted border and shadow, across the whole app.

## v2.3.0

Motion and feedback polish: the interface moves only what the compositor can, keyboard users see one clear focus ring, and a finished conversion gets a quiet chime and a small burst.

## New features

- **A sound when a conversion finishes.** A short, quiet chime (a rising pair when everything converted, a falling one when something failed), made by the app itself with no sound file, played with the platform's own player. Watch folders stay silent. It can be turned off in Settings → General.

## Improvements

- **One focus ring everywhere.** Keyboard focus draws a 2 px ring in the accent colour around the control; the existing accessibility setting decides whether it shows.
- **Results are announced.** The progress card's title is a polite live region for screen readers, following the accessibility setting.
- **Larger icon targets.** Every icon-only button is at least 24 by 24 pixels (WCAG 2.5.8).
- **Toast cards fade in on the compositor**: the entrance no longer animates a layout property, so a stack of cards costs no layout passes.
- **A burst of confetti when a job ends well**, drawn with Avalonia primitives, stopped when it is over, and gone entirely with reduced motion.

## Bug fixes

- **The Connect pairing PIN survives one rotation.** It stays valid through the next 30-second window, so a PIN read just before it changed does not fail while it is typed on the phone.

## v2.2.1

Security and stability fixes for Connect, and a Develop preview fix.

## Bug fixes

- **Connect is safe under parallel requests.** The session was shared by request threads without a lock: the PIN lockout could be bypassed by parallel guesses, the single-use pairing code could be redeemed twice, and the device list could fail while being changed.
- **Connect's uploads and quota hold.** A failed upload no longer leaves a partial file, the 2 GB quota counts what the shared folder already holds (also across restarts), and uploads up to 500 MB work: Kestrel's 30 MB default was quietly refusing them.
- **The phone page's WebSocket checks where it comes from**, like the other requests.
- **Develop reports an unreadable picture** instead of failing in the background.

## v2.2.0

The big format update: dozens of new formats and readers, a full PDF toolbox, the Sign, Develop, Clean and Connect tools, and envelopes that convert the file inside a signed or backup file.

## New features

- **A PDF toolbox.** Page ranges take `odd`, `even` and `reverse`; Split can make one file every N pages, a number of equal parts, or one file per range; merged PDFs can have a blank page between files; several pages can go on one sheet; annotations and forms can be flattened; a PDF can be made grayscale; `--pages` sets the pages on the command line.
- **Editable slides.** PDF to PPTX puts each page's text in editable text boxes over the page picture, not only a picture per slide.
- **Sign PDF.** A typed, drawn or pictured signature placed on a PDF page, saved as a copy.
- **Develop.** A picture or camera RAW with exposure, white balance, tone, colour and sharpness sliders, a live preview, and a save.
- **Clean.** Finds e-mail addresses, phone numbers and card numbers on a page with OCR and covers them in black on a copy.
- **Connect.** A phone reaches the computer over the local Wi-Fi with a PIN or a one-time link, sends notes and files, and gets a notification pushed back; paired phones can be disconnected at any time. Nothing goes to the Internet.
- **Envelopes.** A signed `.p7m` and a generic `.bak` (or Word `.wbk`) are converted as the file inside them, so P7M to PDF to JPG is one conversion.
- **Many new formats, read**: Krita, SRTM elevation tiles, CALS raster, animated cursors, Valve VTF and Blizzard BLP textures, Paint.NET documents, XML and binary property lists, FASTA / PHYLIP / NEXUS alignments, MDL MOL structures, Obsidian Canvas, XMind, draw.io, Final Cut FCPXML, KuGou KRC lyrics, Blu-ray SUP subtitles (with OCR), Studiomdl SMD, Autodesk 3DS, OpenStreetMap, Garmin FIT, RTZ routes, GeoPackage, Sogou dictionaries, jamovi OMV, XLSB workbooks, XPS and OpenXPS, VPK / GMA / BSP archives, BIN/CUE images, DAV, FLIC, Bink, HLS, tracker modules and MIDI.
- **Many new formats, written**: GIMP and Adobe palettes, MIDI to MusicXML sheet music, iPhone M4R ringtones, Final Cut Pro 7 XML, SMD and 3DS through the model engine, ZIP package aliases (Minecraft packs, NuGet, Android and Windows packages).

## Improvements

- **A shared DXT decoder** for the texture readers, and one embroidery SVG writer for DST, JEF and PES.
- **Settings schema 49**: Sign PDF joins the PDF tools.
- **PDF passwords are DPAPI-protected on Windows** (from v2.1.1).

## Bug fixes

- **Shaping replans only go through envelopes** when there is one, so a file needing complex-script shaping still takes the LibreOffice route.
- **Engine pages and donut expectations** updated for every new reader.

## v2.1.1

Password protection and refreshed actions: saved PDF passwords are DPAPI-protected on Windows, and CI cache actions move to v6.1.0.

## Improvements

- **PDF passwords protected at rest on Windows.** Presets store the password DPAPI-protected (`passwordProtected`) instead of in clear text, including in the persistent queue file. Older builds ignore the new field safely.
- **CI cache actions updated.** `actions/cache` steps move from the pinned v5 commit to v6.1.0, still pinned by full SHA.

## v2.1.0

The command line is complete: statistics, batch manifests and shell completions join the CLI, and switches and progress bars announce their purpose.

## New features

- **CLI statistics.** `morfa stats` (with `--json`) reports conversions, success rate, bytes and top formats and presets from the same history as the Home dashboard.
- **Batch manifests.** `morfa batch jobs.json` runs every job in a format-1 manifest in order, supports `--dry-run` and `--json`, and keeps going after a failed job.
- **Shell completions.** `morfa completions powershell|bash|zsh` prints a completion script for the command.

## Improvements

- **Accessible switches and progress bars.** Settings switches, the watch folder toggle and progress bars carry screen-reader names.
- **Quieter Dependabot.** Proposals for the blocked Magick.NET 15 and PDFsharp 6.5+ majors are ignored with the reasons recorded.

## v2.0.2

Second perfection pass: the deferred major library updates land where they are safe, and icon-only buttons announce their names.

## Improvements

- **SkiaSharp 4 and Svg.Skia 5.2.5.** Drawing code migrated to `SKPathBuilder` and `SKFont`; builds stay at zero warnings.
- **Newer engines.** PDFtoImage 6, Unhwp 0.25 and Microsoft.Extensions 11 are adopted. Magick.NET stays at 14 because 15 dropped the macOS Intel native library; PDFsharp stays at 6.2.4 because 6.5 needs an account license key.
- **Accessible icon buttons.** Close, dismiss, move and remove icon buttons in notices, toasts and editors now carry screen-reader names.
- **Steadier tests.** The FBX byte-fuzz test no longer asserts a wall-clock bound under parallel load.

## Bug fixes

- **Fixed a native builder leak** when outlining shaped text for SVG output.

## v2.0.1

Perfection pass: libraries refreshed inside their major versions, every CI action pinned to a commit, and `main` is protected.

## Improvements

- **Libraries updated.** Avalonia 12.2.1 and the converter libraries (ACadSharp, AngleSharp, Markdig, PDFsharp remains at 6.2.4 on purpose) are refreshed within their major versions.
- **Supply chain pinned.** Every GitHub Actions step now uses a full commit SHA instead of a floating major tag.
- **Branch protection on.** `main` requires pull requests and the `build` and `changes` checks, with linear history.

## v2.0.0

The big v2 update: conversions survive a restart, the donut works from the keyboard, workflows can be saved and run again, history is searchable, and watch folders route files by rule.

## New features

- **Persistent conversion queue.** Jobs are saved to `.queue-v2.json` and resume after a restart. `morfa queue list`, `pause`, `resume` and `clear` control them.
- **Donut keyboard and search.** Arrow keys move between slices, Enter activates, Tab flips, and typing narrows the slices. Recently used presets move to the front.
- **Saved workflows.** Recipe files with version 2 store repeatable steps. `morfa run recipe.json FILES...` runs them with temporary intermediates and stable final paths.
- **History dashboard.** Home searches by text, format, state, preset and watch folder. Entries can be pinned, tagged and annotated.
- **JSON history export.** Home exports the full history to JSON alongside the existing CSV.
- **Conditional watch folders.** Rules can route files by name, format and size, delete old outputs, and remember files that failed too often so a restart does not retry them forever.
- **Engine manager.** `morfa engines list|verify|pin|offline|online` inspects optional engines, verifies checksums, records advisory pins and blocks downloads.
- **Configuration bundles.** `morfa config export|import` moves settings, presets and profiles as one JSON file without passwords or file contents.
- **CLI dry run and events.** `morfa convert --dry-run` shows the planned route and output without writing, and `--json-events` emits machine-readable progress.
- **CLI doctor.** `morfa doctor` checks settings, engines, disk space and platform permissions, with `--fix` for safe repairs.

## Improvements

- **Settings schema 47 and 48.** Queue, workflow, rule, accessibility, diagnostics and engine options get their own settings sections, with backups before migration.
- **Cross-process queue writes.** A named mutex keeps the app and the CLI from overwriting each other's queue updates.
- **Recent thumbnails.** Only the oldest fifth of the thumbnail cache is evicted, so a full cache no longer reloads the whole list.
- **Multi-monitor donut.** The radial window stays inside the working area of the screen that contains the pointer.
- **Bilingual docs.** README and the release notes stay in sync in English and Bahasa Indonesia.

## Bug fixes

- **Quit no longer abandons conversions.** Running jobs are cancelled and drained before services are disposed.
- **Merged jobs report failures.** A failed merge marks its files failed instead of counting them as converted.
- **XML output filters forbidden characters.** XHTML links keep only safe schemes, SVG releases native Skia memory, and Pandoc media paths are rewritten only inside image targets.
- **Thunar and installer safety.** A broken Thunar config no longer aborts other file manager entries, and the Linux installer leaves a foreign `~/.local/bin/morfa` alone.
- **Settings writes are safer.** Readers share delete, renames are retried, and stale temporary files are swept at startup.
- **Watch retention is precise.** Only outputs recorded for the rule are deleted, and retention runs even when no new files arrive.
- **Engine downloads honour offline mode.** The offline switch blocks the installer, including OCR language packs.

## v1.3.0

Stability refresh: exits cancel in-flight conversions, merge jobs report failures properly, watch folders retry transient problems, and a new CSV export joins Home.

## New features

- **Export history as CSV.** A new button on Home writes the recent conversions (date, preset, state, sources, outputs, failures) to a UTF-8 CSV file.

## Bug fixes

- **Exiting Morfa now cancels running conversions.** Quit used to abandon jobs mid-run, leaving half-written files at user-visible paths.
- **Merged jobs no longer report zero failures.** A merge that converted every part but failed to stitch them now fails the files themselves, so the batch can be retried and watch folders no longer credit it as converted.
- **Failed watch-folder batches are re-queued with fresh stability.** Up to three attempts per session before they count as failed.
- **Settings migrations no longer skip when profiles.json is missing.** A migration could be silently lost even with the schema still bumped.
- **The colour of the danger brush in dark mode is readable.** White text on a light red was unreadable; danger is now a solid strong red.
- **Primary CTA buttons styled again.** The `accent` class used by Install, Launch, retry and similar actions had no style; they now render as filled accent buttons.
- **Enabling a context menu with a broken Thunar config fails cleanly.** Only the export fails, not the whole SetContextMenu call.
- **Disabling the context menu keeps going past a broken Thunar config.** The other file manager entries are removed regardless.
- **The Linux installer no longer replaces a foreign `~/.local/bin/morfa`.** It refreshes only a Morfa-created symlink; otherwise it leaves it alone and reports.
- **Linux and macOS uninstallers continue when Morfa cannot clean up its registration.** The rest of the uninstall still runs.
- **Output name resolution stops after 1000 numbered candidates.** A pathological watched folder cannot spin this forever.
- **Settings writes use a delete-share, retry the rename, and sweep stale `.tmp` files at startup.**
- **Passwordless shortcuts are no longer resurrected by the migration.** The migration that re-added empty trigger lists is gone.
- **Trigger entries keep `.exe` matching case-insensitively.** Leading `.exe` was stripped from the middle of names before; now it is stripped only at the end.
- **Markdown media paths rewritten by a Pandoc round-trip are replaced only inside image targets.** A plain string that happened to match the path elsewhere in the document is untouched.
- **SVG conversions free their native Skia picture when done.**
- **XHTML exports keep only recognised http/https/mailto/ftp/ftps/tel link schemes.** Other schemes are kept as text, not turned into clickable links.
- **XML output filters characters that XML 1.0 forbids.** A corrupted unicode escape in a cell no longer breaks the file.
- **FFmpeg concat lists use forward slashes.** Paths from Windows no longer need double-escaping.
- **Watch-folder status updates now run on the UI thread.** Previously the DataContext-bound state may have been updated from a background thread.

## Improvements

- **Recent-conversion thumbnails evict the oldest fifth instead of flushing all.** A full cache no longer reloads the entire list from disk; hot entries survive.
- **Piped concurrency: Planner order is built in linear time and the sanitizer reuses one frozen character-set.** Allocation on every conversion path goes down.
- **Settings schema is only raised, never lowered.** A settings file written by a newer build keeps its newer schema marker on a downgrade.

## v1.2.2

Stability refresh: the queue no longer dies mid-batch, watch folders honor cancellation and retry transient failures, and several converter bugs that could corrupt files are fixed.

## Bug fixes

- **Conversions no longer stop after one file fails.** A job-finished handler that recorded the history could throw and kill the queue worker, leaving every following file stuck. Handlers are now isolated.
- **Watch folders stop cleanly.** The stop token was not passed to the conversion job, so a running batch blocked shutdown forever and rule changes could double-start a watcher. Conversions now honor the token, applying rules is serialized, and the apply race that could leak watchers is gone.
- **Watch folders retry failed batches.** A batch whose conversion could not start (preset deleted, engine missing) was dropped forever. It is now re-queued with a cap of three attempts per file per session.
- **DICOM files no longer overflow their pixel count.** Rows times columns wrapped a 32-bit integer for large images, making the pixel-data guard useless and allocation failures silent.
- **KF8 (Kindle) books no longer write mojibake.** Part files carried a UTF-8 BOM over Latin-1 bytes, so non-ASCII text was unreadable. They are now decoded with the header's code page.
- **Native pixel buffers from Magick.NET are now disposed.** Three call sites kept native memory alive longer than needed.
- **Cleared shortcut lists are no longer resurrected.** A settings migration re-added default triggers whenever the list was empty, so deleting every shortcut did not stick.
- **Settings and watch state are written via a unique temp file.** Two processes (app and CLI) could write to the same `.tmp` file and publish a mixed file.

## Improvements

- **Catalog ordering is allocation-free.** Converter priorities are precomputed once, and the ordered list is built in linear time.
- **Output path sanitizing reuses one frozen character set,** saving the concat allocation on every output path.
- **Clip cutter window uses one route planner** for every dropped path instead of rebuilding one per path.
- **Obsolete APIs replaced.** `PlaceholderText` instead of `Watermark`; `BoundingBox` instead of removed `Bounds` / `GlyphRectangle`; `cref` qualified for clarity.

## v1.2.1

Morfa ships the "What's new in Morfa 1.2.0" slides, a tidier About page and a softer chrome, and drops the first-run sample.

## New features

- **What's new in Morfa 1.2.0.** Updating now plays three slides: the two-row top bar, the general page scrolling by, and the panels dropping below the content on narrow windows.

## Improvements

- **A softer chrome.** The window, every page and Setup were restyled: warmer page and surface colours, smaller type, rounder corners, lighter shadows.
- **The first-run sample is gone.** The "Convert the sample" card no longer appears on Home; Morfa opens on a clean drop zone.

## Bug fixes

- **The third-party notices on About are readable.** They open full width now: the heading is no longer clipped and the licence table wraps normally instead of one character per line.

## v1.2.0

Morfa's whole main window and every page were redesigned: two-tier top navigation, a distinct layout per page, and panels that stack below the main content when the window is narrow.

## Improvements

- **Two-tier top bar.** The sidebar is gone: the first row carries the brand, the four groups and the download, GitHub, Sponsor and version tools; the second row shows the pages of the selected group and remembers the last one you used.
- **A distinct layout per page.** Home opens with a bigger drop zone and a recent-conversions column; the donut toolbar editor is built around a profile pill row and a full-width palette tray; presets are a card gallery next to the editor; shortcuts open on a hook status strip with two bottom panels; watch folders are a flow of panels; engines switch between optional packages and the priority order; theme gains a live preview that stays visible while you scroll; general lists its sections in a table of contents; about opens with a hero and three panels side by side.
- **Panels stack when the window is narrow.** At the minimum width, the side panels drop below the main content instead of squeezing or scrolling sideways.

## Bug fixes

- **The donut toolbar page opens at the top.** The palette tabs no longer scroll the page down to the selected tab.


## v1.1.0

New users can try Morfa with a bundled sample, skip the engine step without any fuss, and move their presets between PCs.

## New features

- **First run with something to try.** A built-in sample picture waits on Home: one click converts it to JPEG, so the first conversion needs no file of your own.
- **Engines on your terms.** The engine step now leads with skipping; most formats already work, and the engines stay optional until a format actually needs one.
- **Several ways to sponsor.** The Sponsor window returns with five options: GitHub Sponsors, Saweria, SociaBuzz, Bagibagi and Buy Me a Coffee.
- **Safer preset imports.** A preset bundle saved by a newer format is now refused with a clear message.

## v1.0.0

Morfa now looks and behaves like its own product instead of its Filee ancestor.

## Improvements

- **Own identity, everywhere.** The logo, window icons, Setup and accent colour switched from the inherited donut and purple to the teal morfa mark.
- **Sponsor goes straight to GitHub.** The Sponsor button now opens GitHub Sponsors directly instead of a window listing outside services.

## v0.1.1

The logo, window icons, Setup and accent colours now use the product's own identity.

## Improvements

- **Own identity, everywhere.** The logo, window icons, Setup and accent colour switched from the inherited donut and purple to the teal morfa mark.
- **Sponsor goes straight to GitHub.** The Sponsor button now opens GitHub Sponsors directly instead of a window listing outside services.

## v0.1.0

Morfa's first standalone release: the drag-and-drop file converter, reworked from Filee's source.

## New features

- **A donut at the cursor.** Hold a key, drag your files and drop them on a format; only formats that fit the files appear.
- **263 formats, no other software.** Images, PDF, Word, Excel, PowerPoint, HWP, e-books, archives, fonts, CAD, 3D models and geospatial data work without Office, Hancom Office or LibreOffice.
- **Straight from the browser.** Drag a picture, a link to a file or a download out of Chrome, Edge, Firefox or Safari the same way.
- **Crop before converting.** The Crop slice opens pictures one by one, and only the chosen part is saved.
- **Cut a clip.** Cut a clip out of a video with a timeline, music, fades and silence removal.
- **Watch folders.** Convert every file that lands in a folder you choose.
- **Two sides to every donut.** Press Tab or turn the mouse wheel while it is open to reach less common formats and tools.
- **English and Indonesian UI.** English by default; switch to Bahasa Indonesia in Settings.

## Improvements

- **Inspired by Filee.** Morfa is a reimplementation inspired by [Filee](https://github.com/KnifeLemon/Filee), reworked into its own project with its own namespaces, structure and identity. The converter engine catalog, pipeline and donut toolbar design come from Filee's MIT-licensed source.
- **Parallel conversions.** Many files convert at once, and multi-step routes (HWP to HWPX to DOCX) are found automatically.
- **Recent conversions.** Every result shows on Home with a thumbnail.

