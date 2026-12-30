using NutClient.Core;

namespace NutClient.Tests;

public class PowerTests
{
    [Theory]
    [InlineData("ups.realpower=156.0 ups.realpower.nominal=600 ups.power=206.7 ups.power.nominal=1000 ups.load=26", 156, "W", 26, false)]
    [InlineData("ups.realpower=150 ups.load=20", 150, "W", 20, false)]
    [InlineData("ups.power=250 ups.power.nominal=1000 ups.realpower.nominal=600 ups.load=26", 250, "VA", 25, false)]
    [InlineData("ups.realpower.nominal=865 ups.power.nominal=1500 ups.load=20", 173, "W", 20, true)]
    [InlineData("ups.power.nominal=1500 ups.load=20", 300, "VA", 20, true)]
    [InlineData("ups.realpower=0 ups.realpower.nominal=600 ups.load=10", 60, "W", 10, true)] // 0 = not measured
    [InlineData("ups.realpower=0 ups.realpower.nominal=600 ups.load=0", 0, "W", 0, false)]
    [InlineData("ups.realpower=n/a ups.realpower.nominal=600 ups.load=10", 60, "W", 10, true)]
    public void Uses_the_best_available_value(string variables, double value, string unit, double percent, bool calculated)
    {
        var power = Read(variables)!;
        Assert.Equal((value, unit, calculated), (Math.Round(power.Value, 6), power.Unit, power.Calculated));
        Assert.Equal(percent, power.Percent!.Value, 6);
    }

    [Theory]
    [InlineData("ups.status=OL")]
    [InlineData("ups.load=20")]
    [InlineData("ups.realpower.nominal=600")]
    [InlineData("ups.realpower=-1 ups.load=-1 ups.realpower.nominal=600")]
    public void Unknown_without_usable_values(string variables) => Assert.Null(Read(variables));

    private static PowerReading? Read(string variables) => new UpsReading(
        variables.Split(' ').Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1])).Power;
}
