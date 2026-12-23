using System.Globalization;

namespace ExamDuty.Core.Rules;

public static class CampusRoomRules
{
    public static int? Floor(string block, int first, int last, string code)
    {
        if (!code.StartsWith(block, StringComparison.OrdinalIgnoreCase) || code.Length != block.Length + 3 ||
            !int.TryParse(code.AsSpan(block.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
            number < first || number > last || number % 100 == 0)
        {
            return null;
        }
        return number / 100 - 1;
    }

    public static int? EvaluationFloor(string block, string code)
    {
        var last = block switch { "L" => 522, "Q" or "I" => 322, _ => 0 };
        var floor = Floor(block, 101, last, code);
        return floor.HasValue && int.Parse(code.AsSpan(2), CultureInfo.InvariantCulture) <= 22 ? floor : null;
    }

    public static int Invigilators(int seated) => (seated + 29) / 30;

    public static bool ValidCapacity(int normal, int exam) => normal > 0 && exam > 0 && exam <= normal;
}
