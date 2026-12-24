using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>Whole test evenings: a car with a planted best setup, a driver who feels it, and the engineer in between.</summary>
public sealed class GarageEveningTests
{
    [Fact]
    public void First_look()
    {
        var stage = new GarageStage(GarageSetups.Gt3()) { Truth = values => new CarTruth(0.25f * MathF.Abs(GarageStage.NumberOf(values["Chassis/FrontBrakes/ArbBlades"]) - 2)) };
        Assert.Fail("\n" + new GarageDriver(stage).Evening(70).Talk);
    }
}
