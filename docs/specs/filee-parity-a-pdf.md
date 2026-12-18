# Spec: Filee parity A, PDF and document flows

Goal: bring the PDF and document features of Filee 2.7.0 to Morfa, reimplemented in Morfa's own architecture.

## Features

| Feature | Input | Output |
|---------|-------|--------|
| Page range expressions | `odd`, `even`, `reverse`, mixed with ranges like `1-3, odd` | The same zero-based page index list every PDF tool uses |
| Split variants | A PDF and a mode: by pages, every N pages, equal parts, one file per range | One PDF per part, numbered |
| Blank pages between merged files | Several PDFs and a toggle | One PDF where each file starts on a new page, padded with blank pages when needed |
| PDF/A | A PDF | A PDF/A-2b file when the writer supports it, otherwise a clear refusal |
| Grayscale PDF | A PDF | Every page rendered in gray |
| Flatten PDF | A PDF with forms or annotations | A PDF with them burned into the page content |
| Sign PDF | A PDF plus a drawn, typed or photographed signature | A copy with the signature placed on a chosen page |
| PST mailboxes | A `.pst` file | A folder or ZIP of EML files |
| XLSX tables to PDF | A spreadsheet | A PDF of its tables through the existing sheet path |

## Constraints

- Every feature is a Morfa preset or tool reached from the donut, the CLI and watch folders like the existing ones.
- Page ranges are parsed in one place (`PageRange`) and reused by every tool.
- New formats register in `FormatRegistry` with tests for detection and edges.
- No code, asset or text is copied from Filee. Behaviour is the reference, the implementation is Morfa's.
- English source code and comments; Indonesian only in README.id.md and CHANGELOG.id.md.

## Done criteria, machine checkable

1. `PageRange.Parse("odd", 10)` returns pages 0, 2, 4, 6, 8; `even` returns 1, 3, 5, 7, 9; `reverse` returns the pages in reverse order; mixed expressions keep document order without duplicates.
2. Split by pages, every N pages, equal parts and per range each produce the expected number of files with the expected page counts, tested with a renamed PDF merger fake.
3. Merging two PDFs with blank-page padding produces a document whose page count is the sum rounded up to each file's boundary and whose first page of each file is the original first page.
4. Grayscale and flatten produce a PDF that opens and whose rendered page is gray only, tested with PDFium rendering.
5. PDF/A either writes a valid output tested by the writer's own check, or is refused with `error.pdfa_unsupported`; it never writes a broken file silently.
6. Sign PDF writes a copy with the signature drawn and leaves the source untouched; headless UI test places it on the chosen page.
7. PST to EML is refused with a named error when the PST engine is absent, and extracts one EML per message when the engine is present (engine-gated test).
8. `dotnet build Morfa.slnx` reports 0 errors and 0 warnings.
9. `dotnet test Morfa.slnx` passes in every test project.
10. `dotnet format Morfa.slnx --verify-no-changes --no-restore --severity warn` exits 0.
