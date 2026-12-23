# Refactoring record

## Extracted date and time overlap logic

- **Before:** `ExamSession.OverlapsWith` and the allocation rule engine each needed to express the same same-day interval comparison.
- **After:** `ExamSession.OverlapsWith` delegates to the framework-free `TimeWindow.OverlapsWith` method, so the date and end-boundary behavior has one implementation.
- **Reason:** A session ending exactly when another begins must be treated the same way in both session validation and staff assignment checks.
- **Evidence:** `TimeWindowTests` and `ExamSessionTests` cover adjacent, nested, partial, and different-date windows; the full solution test suite passes.
- **Commit:** the refactoring predates the first local commit and is included in that baseline.

## December release refactoring

- Draft generation previously deleted the old assignments in one save and added the new assignments in a second independent save. It now applies a set difference and writes the audit record in the same transaction. This preserves kept manual sources and removes the window in which a failed insert could leave an empty draft. Roster persistence tests exercise both generation modes.
- The staff edit error path sent the edit view the plain input model. It now reloads the edit page data and returns the view's expected model, so an invalid submission can still display field and availability information.
