# Spec: Filee parity A, PDF and document flows

Goal: bring the PDF and document features of Filee 2.7.0 to Morfa, reimplemented in Morfa's own architecture.

## Features

| Feature | Input | Output |
|---------|-------|--------|
| Page range expressions | `odd`, `even`, `reverse`, mixed with ranges like `1-3, odd` | The same zero-based page index list every PDF tool uses; `Ordered` keeps reverse order for one-document outputs |
| Split variants | A PDF and a mode: by pages, every N pages, equal parts, one file per range | One PDF per part, named `_p5` or `_p51-100`, repeats numbered |
| Blank pages between merged files | Several PDFs and a toggle | One PDF with a blank page between files, sized like the next file's first page |
| Pages per sheet (N-up) | A PDF, a count such as 2, 4, 6, 8, 9 or 16 | One sheet per group with the pages scaled into a grid |
| Grayscale PDF | A PDF (page range applies) | Every page in gray, through Ghostscript (a named error when it is absent) |
| CLI pages | `--pages "1-3, odd"` | The preset's page range overridden for one run |
| Sign PDF | A PDF plus a drawn, typed or photographed signature | A copy with the signature placed on a chosen page |
| PST mailboxes | A `.pst` file | A folder or ZIP of EML files |

PDF/A is not in this phase: Filee has it only for documents and vectors, and Morfa already has it there (`DocumentOptions.PdfA`, LibreOffice and SVG writers).

## Constraints

- Every feature is a Morfa preset or tool reached from the donut, the CLI and watch folders like the existing ones.
- Page ranges are parsed in one place (`PageRange`) and reused by every tool.
- New formats register in `FormatRegistry` with tests for detection and edges.
- No code, asset or text is copied from Filee. Behaviour is the reference, the implementation is Morfa's.
- English source code and comments; Indonesian only in README.id.md and CHANGELOG.id.md.

## Done criteria, machine checkable

1. `PageRange.Parse("odd", 10)` returns pages 0, 2, 4, 6, 8; `even` returns 1, 3, 5, 7, 9; `reverse` selects every page and `Ordered` returns them reversed; mixed expressions keep ascending order without duplicates, and `Parts` keeps each comma part.
2. Split by pages, every N pages, equal parts and per range each produce the expected number of files with the expected page counts and suffixes.
3. Merging two PDFs with blank-page padding produces a PDF with one extra page between the files.
4. Four pages on one sheet produce one A4 page.
5. Grayscale output renders with R = G = B on every pixel (skipped without Ghostscript).
6. `--pages` changes the page range of a CLI conversion.
7. Sign PDF writes a copy with the signature and leaves the source untouched; headless UI test places it on the chosen page.
8. PST to EML is refused with a named error when the PST engine is absent, and extracts one EML per message when it is present.
9. `dotnet build Morfa.slnx` reports 0 errors and 0 warnings.
10. `dotnet test Morfa.slnx` passes in every test project.
11. `dotnet format Morfa.slnx --verify-no-changes --no-restore --severity warn` exits 0.
