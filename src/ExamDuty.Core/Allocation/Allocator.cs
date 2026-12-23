using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Allocation;

/// <summary>Creates a deterministic allocation that balances staff workload.</summary>
public sealed class Allocator
{
    private readonly RuleValidator _ruleValidator;

    /// <summary>Creates the allocator with the shared assignment rule checker.</summary>
    /// <param name="ruleValidator">The rules used to approve each assignment.</param>
    public Allocator(RuleValidator ruleValidator)
    {
        ArgumentNullException.ThrowIfNull(ruleValidator);
        _ruleValidator = ruleValidator;
    }

    /// <summary>Fills room sessions in scarcity order and reports every unfilled place.</summary>
    /// <param name="request">Staff, slots, and optional current assignments.</param>
    /// <returns>The generated assignments, vacancies, and staff workloads.</returns>
    public AllocationResult Generate(AllocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Staff);
        ArgumentNullException.ThrowIfNull(request.Slots);
        ArgumentNullException.ThrowIfNull(request.ExistingAssignments);

        var staffById = request.Staff.ToDictionary(staff => staff.Id);
        var slotsByRoomSessionId = request.Slots.ToDictionary(slot => slot.RoomSessionId);
        var runtimes = request.Staff.ToDictionary(
            staff => staff.Id,
            staff => new StaffRuntime(staff));
        var assignments = new List<AssignedDuty>();

        if (request.KeepExisting)
        {
            foreach (var assignment in request.ExistingAssignments)
            {
                if (!staffById.ContainsKey(assignment.StaffId) ||
                    !slotsByRoomSessionId.ContainsKey(assignment.RoomSessionId))
                {
                    throw new ArgumentException(
                        "Every existing assignment must refer to a listed staff member and room session.",
                        nameof(request));
                }

                assignments.Add(assignment);
                runtimes[assignment.StaffId].Add(assignment);
            }
        }

        var orderedSlots = request.Slots
            .Select(slot => new
            {
                Slot = slot,
                Scarcity = staffById.Values.Count(staff =>
                    _ruleValidator.Validate(staff, slot, runtimes[staff.Id].Duties).IsValid)
            })
            .OrderBy(item => item.Scarcity)
            .ThenBy(item => item.Slot.Window.Date)
            .ThenBy(item => item.Slot.Window.Start)
            .ThenBy(item => item.Slot.RoomSessionId)
            .Select(item => item.Slot)
            .ToArray();

        var vacancies = new List<Vacancy>();

        foreach (var slot in orderedSlots)
        {
            var assignedToSlot = assignments.Count(assignment => assignment.RoomSessionId == slot.RoomSessionId);
            var filledPlaces = Math.Min(assignedToSlot, slot.Required);

            while (filledPlaces < slot.Required)
            {
                var eligible = new List<StaffRuntime>();
                var rejectionCounts = new Dictionary<RuleCode, int>();

                foreach (var runtime in runtimes.Values)
                {
                    var validation = _ruleValidator.Validate(runtime.Profile, slot, runtime.Duties);
                    if (validation.IsValid)
                    {
                        eligible.Add(runtime);
                        continue;
                    }

                    foreach (var violation in validation.Violations)
                    {
                        rejectionCounts[violation.Code] = rejectionCounts.GetValueOrDefault(violation.Code) + 1;
                    }
                }

                if (eligible.Count == 0)
                {
                    vacancies.Add(new Vacancy(
                        slot,
                        slot.Required - filledPlaces,
                        new Dictionary<RuleCode, int>(rejectionCounts)));
                    break;
                }

                var selected = eligible
                    .OrderBy(runtime => runtime.TotalHours)
                    .ThenBy(runtime => runtime.Duties.Count)
                    .ThenBy(runtime => runtime.Profile.Id)
                    .First();
                var assignedDuty = new AssignedDuty(
                    selected.Profile.Id,
                    slot.RoomSessionId,
                    slot.SessionId,
                    slot.Window);

                assignments.Add(assignedDuty);
                selected.Add(assignedDuty);
                filledPlaces++;
            }
        }

        var workloads = runtimes.Values
            .OrderBy(runtime => runtime.Profile.Id)
            .Select(runtime => new StaffWorkload(
                runtime.Profile.Id,
                runtime.Duties.Count,
                runtime.TotalHours))
            .ToArray();

        return new AllocationResult(
            Array.AsReadOnly(assignments.ToArray()),
            Array.AsReadOnly(vacancies.ToArray()),
            Array.AsReadOnly(workloads));
    }

    private sealed class StaffRuntime
    {
        public StaffRuntime(StaffProfile profile)
        {
            Profile = profile;
        }

        public StaffProfile Profile { get; }

        public List<AssignedDuty> Duties { get; } = [];

        public decimal TotalHours { get; private set; }

        public void Add(AssignedDuty assignment)
        {
            Duties.Add(assignment);
            TotalHours += (decimal)(assignment.Window.End - assignment.Window.Start).TotalHours;
        }
    }
}
