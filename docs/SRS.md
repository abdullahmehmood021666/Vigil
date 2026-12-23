# Vigil requirements

Vigil manages academic data and campus resources across departments. Operations work in one active examination period at a time. The build uses .NET 9, ASP.NET Core MVC, Identity, SQL Server and SignalR. The original specification is in Agent Build Plan.pdf.

| Requirement | Acceptance behavior | Evidence |
|---|---|---|
| FR-01 | Sign in and out, enforce roles, lock after repeated failed sign-ins and allow password changes. | Account and publication integration tests |
| FR-02 to FR-03 | Maintain staff, account links, duty limits and unavailable intervals. | Staff unit and integration tests |
| FR-04 to FR-05 | Maintain active period, course sessions, rooms and staffing requirements. Prevent time overlaps in the same room and reject deletion while duties depend on the record. | Schedule setup tests |
| FR-06 to FR-08 | Generate a draft, show vacancies and workload, and browse by staff, date or room. | Allocator, roster and SQL performance tests |
| FR-09 | Reject replacement when any shared rule fails and leave the draft unchanged. | VS-07 integration test |
| FR-10 | Show staff duty sheets, offer a print layout and export the latest version as CSV. | Publication test and local route smoke check |
| FR-11 to FR-12 | Publish numbered snapshots, revise the draft, compare versions, record notices for affected staff and send live updates. | Publication WebSocket test and immutability tests |
| M11-R Admin | Provision the first Super Administrator through host configuration. Allow that role to provision coordinators, review users and roles, change eligible lower-role assignments, activate or deactivate accounts, and view system account audit events. | `SystemAccountIntegrationTests` |
| M12 Academic | Manage departments, semesters, faculty, courses, sections and teaching assignments. Preview and transactionally import structured timetables with source citations and overlap checks. | Academic campus integration tests and source dataset |
| M12 Campus | Manage room types, capacity, ownership and dated occupancy. Allocate eligible rooms before generating staff duties. | Campus rule and SQL integration tests |
| M12 Identity | Provide scoped operational access for both administrative roles, required first-login password changes, protected administrator accounts and lower-role password reset. | System account and publication integration tests |

Hard rules cover inactive staff, unavailable times, overlapping duties, duplicate placement, total caps and daily caps. Adjacent intervals are allowed. The allocator sorts by scarcity, then start time and ID. Among eligible staff it chooses the lowest workload, then fewest assigned duties and lowest staff ID. Greedy allocation can leave a vacancy even if another arrangement could fill it.

Super Administrators manage account access and academic configuration. Both Super Administrators and Coordinators manage exam operations, staff records and publication. Coordinators work across all departments. The configured instructor policy can add teaching examination windows to ordinary unavailability. Staff see only their own latest published duties, exports and notices. During an open revision, the last published version remains in force. Identity determines workspace access independently of the account chooser. Administrative changes use existing Identity tables and append-only audit logs. Administrator accounts are protected from role or status changes through the application. A Staff role requires an active linked staff record. Published versions and copied duty fields are immutable. Dates and exam times are local to Karachi. Audit and publish timestamps are stored in UTC and shown in PKT.

Performance targets are five seconds for generation of 600 duties, two seconds for each roster view and two seconds from publication to receipt of the live notice. See [performance evidence](evidence/performance.md), the [academic architecture and permissions](diagrams/academic-campus.md), and the [Vigil 2.2 acceptance report](reviews/vigil-2-2.md). The release also requires a clean Docker run, local configuration without committed secrets, and the manual accessibility and demonstration gates.
