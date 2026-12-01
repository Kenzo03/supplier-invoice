# Repository Guidelines

## Project Structure

This is a .NET 10 Minimal API with a plain JavaScript web page. Application code is in `src/InvoicePortal/`: `Invoices/` contains validation, money handling, and the invoice workflow; `Data/` contains EF Core entities, context, and seed data; `Integration/` contains the Frankfurter client and currency sync. The browser files are in `wwwroot/`. xUnit tests and test helpers live in `tests/InvoicePortal.Tests/`. Design notes, diagrams, and the AI usage log are under `docs/`.

## Build, Test, and Run

- `dotnet build InvoicePortal.slnx` builds the solution.
- `dotnet test` runs the xUnit suite. Tests use in-memory SQLite and stub HTTP; they should not require network access.
- `dotnet run --project src/InvoicePortal` starts the app at `http://localhost:5071`.

The first app run creates a local SQLite database and syncs currencies. For a clean local dataset, stop the app and remove `src/InvoicePortal/invoices.db`.

## Coding Style

Use the existing C# style: four-space indentation, nullable reference types, file-scoped namespaces, and descriptive PascalCase types/methods with camelCase locals and parameters. Keep business rules in `Invoices/` and external API behavior in `Integration/`; keep endpoint wiring in `Program.cs`. The frontend has no framework: use the existing `app.js`, `index.html`, and `styles.css` patterns. No formatter or linter is configured, so keep changes consistent with nearby code.

## Testing Guidelines

Add tests in `tests/InvoicePortal.Tests/` using xUnit. Name test classes after the subject (for example, `InvoiceValidatorTests`) and use descriptive test method names. Cover boundary cases and failure paths, and use the provided fake HTTP handler and test database helpers instead of calling the live currency service. Run `dotnet test` before submitting changes.

## Commits and Pull Requests

Recent commits use short conventional prefixes such as `feat:`, `fix:`, and `docs:`. Follow that pattern with an imperative, specific summary. A pull request should explain the behavior change, note relevant configuration or data-model effects, link any related issue, and include screenshots for visible UI changes. Mention test commands and results.

## Configuration and Data

Keep environment-specific settings in configuration files or environment overrides; never commit secrets. The default database is local and ignored by Git. This project uses `EnsureCreated` rather than migrations, so coordinate any schema changes with the startup initialization and tests.
