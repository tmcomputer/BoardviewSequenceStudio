# BSS Studio (C# WPF) — Rules for Claude Code

## Scope
- You ONLY edit code inside:
  - `src/BSS.Core/`
  - `src/BSS.Parsers/`
  - `src/BSS.SequenceEngine/`
  - `src/BSS.App.Wpf/`
  - `tests/`
- Do NOT edit `data/sequences/*.seq.yaml` directly unless explicitly asked.

## Coding & Safety Standards
- Target .NET 8, C#, MVVM (`CommunityToolkit.Mvvm`).
- Binary parsers (`.brd`, `.fz`, `.asc`, `.tvw`, `.cad`) must use bounds checks, explicit endianness, and return `ParseResult<T>` without throwing on corrupt files.
- Always run `dotnet test` after modifying Core, Parsers, or SequenceEngine.
