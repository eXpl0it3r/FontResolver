# Changelog

## [2.2.0] - 2027-01-01

### Added

- The assemblies are strong-named, so strong-named .NET Framework libraries can reference them. On .NET Framework, everything built against an unsigned version needs a rebuild

### Fixed

- Only the needed parts of a font file are read, which makes the font scan faster

## [2.1.0] - 2027-01-01

The API is the same as in 2.0.0, but some requests return a different font, so generated PDFs can look different.

### Changed

- Fonts with English and localized names are only listed and found by the English ones
- Linked folders (symlinks and junctions) inside a font directory are skipped, use `RegisterCustomFontDirectory()` on their target if you need those fonts
- An empty scan result is cached as well, call `ClearCache()` after installing the first font on a system
- `FontResolver.PdfSharp` references `System.Security.Cryptography.Pkcs` 10.0.16, because PDFsharp 6.2.4 pulls in the vulnerable 8.0.1
- PDFsharp stays on 6.2.4, the last MIT release, 6.5.0 switched to AGPL-3.0
- `ClearCache()` and `RegisterCustomFontDirectory()` wait for a running font scan to finish
- Corrected the description of `Closest` in the README, it only picks faces of the requested family

### Fixed

- `FontResolverPdfSharp` can be used from several threads at once
- `Resolve()` finds installed fonts while another thread clears the cache
- `RegisterCustomFontDirectory()` can be called from several threads and during a font scan
- Windows English font names are preferred over Mac and localized ones
- Font names in all Windows encodings (e.g. Symbol) and on the Unicode platform are read
- SemiCondensed, ExtraLight and spaced names like "Extra Bold" are recognized in fonts without an OS/2 table
- Font files are read completely when the file system returns them in parts
- `Closest` picks the regular face of a family over extra weights like Light
- An empty or blank font name resolves to no font
- Upper case extensions like `.TTF` are found on Linux and macOS
- A subfolder that can't be read is skipped, before it hid all fonts of the directory
- Font files listed by both the platform and the directory scan are only parsed once
- [Linux, macOS] Font files whose names only differ in case are both found
- [Linux] Family names from `fc-list` don't end in `:style=...` anymore
- [Linux] Font discovery doesn't hang anymore when `fc-list` writes a lot of warnings
- [Linux] `fc-list` is also used on systems without `which`
- `FontResolverPdfSharp` could return the upright face for an oblique one
- `FontResolverPdfSharp` with `Strict` uses an oblique face for italic text if there's no italic one

## [2.0.0] - 2026-08-21

### Changed

- [Breaking] `FontResolver` namespace renamed to `FontResolution`
- [Breaking] `FontStyle` renamed to `FontAttributes`
- [Breaking] `FontAttributes` uses `Weight`, `Style`, and `Width`
- [Breaking] `RetrieveAvailableFonts()` renamed to `ResolveAll()`
- [Breaking] `Resolve(...)` and `ResolveAll()` return font metadata
- [Breaking] `FontResolver` and `FontResolverPdfSharp` are the only publicly accessible classes
- `Resolve()` and `ResolveAll()` use the internal font cache
- `FontResolverPdfSharp` only depends on `FontResolver` and no other implementation detail

### Added

- [Linux] Using Fontconfig (`fc list`) if available
- Basic TTF/OTF parser to extract font metadata
- Available fonts and metadata are cached
- `ClearCache()` methods to manually reset the font cache
- Synchronization protection for the cache
- Font resolve strategy to allow for broader font matching
- String comparison parameter to steer the font matching
- Basic CLI to test the library output on different systems

### Removed

- [Breaking] `DiscoverFontFamilies()` removed in favor of `ResolveAll()`

## [1.1.0] - 2025-12-31

### Added

- Basic font families discovery

## [1.0.0] - 2025-12-30

### Added

- Resolve font file path by font name
- Basic directory search
- Register custom font directory
- [Windows] Query the registry for fonts