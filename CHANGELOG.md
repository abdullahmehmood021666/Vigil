# Changelog

## Unreleased

- Show all buildings and configured floors in shared room availability, including buildings awaiting room setup.
- Preview room JSON in a modal before importing. Validate building codes, numeric IDs, duplicates and seating capacities again at confirmation.
- Show password rules before submission and associate change errors with the corresponding field.
- Open exact staff assignments from the workload table and retain the selected staff member through revision and replacement.

- Added independent role login links and an optional private-network HTTPS launcher.
- Added protected draft and room reset workflows, contextual catalog and account editing, timetable preview guidance, and clearer scheduling and roster navigation.

- Verified the independent Docker deployment and documented how to restart it with its existing SQL Server volume.

- Added an explicit, digest-checked Fall 2026 import with an isolated SQL Server profile, private first-login credentials and an empty, fully seated draft.
- Retired automatic demo creation in Windows, Docker and web startup. Kept the original seed fixtures in tests.
- Added the Super Administrator room availability grid inside Campus infrastructure. Strengthened scheduling, room staffing, publication and revision checks.

- The Windows launcher reports package restore and build progress before starting the web health-check timer.

## Vigil 2.2

- Added the academic catalog, source-reviewed timetable import, campus reservations, and seat-based room allocation.
- Expanded Super Administrator access to exam operations and added user access, password reset, and system-wide audit.
- Added first-login password changes and linked teaching responsibilities in the Staff workspace.
- Verified the academic demonstration with separate SQL Server data, both browser themes, an additive migration, and Docker Compose.

## Local demonstration build

- Added coordinator staff accounts, password changes, audit history, exam and room setup, and a room and time roster board.
- Added deterministic allocation with vacancy counts, paged assignment views and rule-checked replacement.
- Added numbered immutable publications, revision comparison, stored notices, and delivery over an authenticated SignalR connection.
- Added staff duty sheets, browser printing and coordinator CSV downloads grouped by staff, date or room.
- Added the Windows launcher, sample schedule, local fonts, Night Desk theme and SQL-backed verification.
