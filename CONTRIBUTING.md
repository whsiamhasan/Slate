# Contributing to Slate

Contributions are welcome — bug reports, feature ideas, documentation improvements, and pull requests.

## Reporting Bugs & Requesting Features
- Open an issue describing the expected behavior, actual behavior, and your Windows version.
- Never include private file paths, personal data, or credentials in screenshots or logs.

## Development Workflow
1. Fork the repository and create a branch from `main`.
2. Make your changes and test locally using `.\build.ps1`.
3. Run `.\out\Slate.exe --self-test` (as Administrator) if you modified `SlateApp.cs` disk scanning or trash logic.
4. Open a pull request with a clear summary of what changed and why.
