using ExamDuty.Core.Rules;
using Xunit;

namespace ExamDuty.Tests.Unit.Rules;

public sealed class CampusRoomTests
{
    [Theory]
    [InlineData("E", 101, 522, "E101", 0)]
    [InlineData("E", 101, 522, "E522", 4)]
    [InlineData("Q", 101, 322, "Q322", 2)]
    [InlineData("I", 101, 222, "I222", 1)]
    [InlineData("I", 101, 222, "I301", null)]
    [InlineData("Q", 101, 322, "E201", null)]
    [InlineData("E", 101, 522, "E200", null)]
    public void FloorFollowsBlockConvention(string block, int first, int last, string room, int? floor)
    {
        Assert.Equal(floor, CampusRoomRules.Floor(block, first, last, room));
    }

    [Theory]
    [InlineData(70, 35, true)]
    [InlineData(35, 70, false)]
    [InlineData(0, 0, false)]
    public void ExamCapacityCannotExceedNormalCapacity(int normal, int exam, bool valid)
    {
        Assert.Equal(valid, CampusRoomRules.ValidCapacity(normal, exam));
    }

    [Theory]
    [InlineData("L101", 0)]
    [InlineData("L522", 4)]
    [InlineData("Q322", 2)]
    [InlineData("I322", 2)]
    [InlineData("L123", null)]
    [InlineData("Q401", null)]
    [InlineData("I300", null)]
    public void EvaluationBlocksHaveTwentyTwoRoomsPerFloor(string code, int? expected) =>
        Assert.Equal(expected, CampusRoomRules.EvaluationFloor(code[..1], code));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(36, 2)]
    public void DutiesUseSeatsInOneRoom(int seated, int expected) =>
        Assert.Equal(expected, CampusRoomRules.Invigilators(seated));
}
