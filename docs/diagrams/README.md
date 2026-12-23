# Vigil diagrams

These Mermaid diagrams describe the application and can be rendered in GitHub or a Mermaid-capable Markdown viewer.

Report figures are also available as SVG: [use cases](use-cases.svg), [architecture](architecture.svg), [data model](domain.svg), [classes](classes.svg), [sequence](sequence.svg) and [states](states.svg).

## Use cases and context

```mermaid
flowchart LR
    A[Super Administrator] --> Access[Provision coordinators and manage account access]
    A --> Audit[Review system account audit]
    C[Coordinator] --> Setup[Maintain staff and exam inputs]
    C --> Draft[Generate and replace draft duties]
    C --> History[Publish, revise and review history]
    C --> Csv[Download duty exports]
    S[Staff] --> Read[Read, print and export own duties]
    History --> Notice[Notify affected staff]
    Notice --> S
```

## System and data flow

```mermaid
flowchart LR
    B[Browser] --> W[Razor MVC and Identity]
    W --> I[Infrastructure services]
    I --> E[(SQL Server)]
    I --> C[Core rules and allocator]
    I --> H[SignalR hub]
    H --> B
```

## Data model

```mermaid
erDiagram
    EXAM_PERIOD ||--o{ EXAM_SESSION : schedules
    EXAM_PERIOD ||--o| ROSTER : owns
    EXAM_SESSION ||--o{ ROOM_SESSION : needs
    ROOM ||--o{ ROOM_SESSION : hosts
    ROSTER ||--o{ DUTY_ASSIGNMENT : contains_draft
    ROOM_SESSION ||--o{ DUTY_ASSIGNMENT : requires
    STAFF ||--o{ DUTY_ASSIGNMENT : assigned
    STAFF ||--o{ UNAVAILABLE_PERIOD : has
    ROSTER ||--o{ ROSTER_VERSION : publishes
    ROSTER_VERSION ||--o{ PUBLISHED_DUTY : copies
    ROSTER_VERSION ||--o{ NOTIFICATION : causes
    STAFF ||--o{ NOTIFICATION : receives
```

## Class responsibilities

```mermaid
classDiagram
    RosterAllocationService --> Allocator
    Allocator --> RuleValidator
    ReplacementService --> RuleValidator
    PublishService --> RuleValidator
    RosterAllocationService --> AppDbContext
    ReplacementService --> AppDbContext
    PublishService --> AppDbContext
    PublishService --> IRealtimeNotifier
    SignalRNotifier ..|> IRealtimeNotifier
```

## Generate, replace and publish

```mermaid
sequenceDiagram
    actor Coordinator
    participant App
    participant Rules
    participant SQL
    participant Staff
    Coordinator->>App: Generate draft
    App->>SQL: Read exam and staff inputs
    App->>Rules: Allocate using shared rules
    App->>SQL: Save draft and audit
    Coordinator->>App: Replace assignment
    App->>Rules: Validate candidate
    alt Valid replacement
        App->>SQL: Save change and audit
    else Rule violation
        App-->>Coordinator: Explain violation
    end
    Coordinator->>App: Publish version
    App->>SQL: Save snapshot, audit and notices
    App-->>Staff: Send affected staff a live notice after commit
```

## Roster states

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Published: publish version 1
    Published --> Revising: start revision
    Revising --> Published: publish next version
```
