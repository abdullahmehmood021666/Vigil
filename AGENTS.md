# Project working rules

- Use `docs/SRS.md` for the application requirements.
- Target the installed .NET 9 SDK through `Directory.Build.props` and `global.json` unless the user changes that choice.
- Keep `ExamDuty.Core` free of EF Core, ASP.NET Core, and SignalR references.
- Implement small vertical slices. Write rule and allocator tests before their implementations.
- Use constructor dependency injection, async EF Core calls, explicit mapping, and result types for expected failures.
- Keep nullable reference types enabled and warnings as errors. Do not add packages without user approval.
- Update `docs/DEVLOG.md` after each milestone. Use conventional commits for verified milestones.
- Run build and tests for completed code changes; report the actual results.
- Ask the user before changing project scope, adding dependencies, or changing the data model after M3.
