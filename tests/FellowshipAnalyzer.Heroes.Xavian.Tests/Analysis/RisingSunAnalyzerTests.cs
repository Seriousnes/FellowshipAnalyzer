using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Heroes.Xavian.Analysis;
using FellowshipAnalyzer.Heroes.Xavian.Modules;

using Shouldly;

using Xunit;

using Spells = FellowshipAnalyzer.Core.Common.Spells.Xavian.Spells;
using Talents = FellowshipAnalyzer.Core.Common.Spells.Xavian.Talents;

using static FellowshipAnalyzer.Heroes.Xavian.Tests.Analysis.XavianAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Xavian.Tests.Analysis;

public sealed class RisingSunAnalyzerTests
{
    private static bool SolarBladesDrifted(XavianCombatLogParser parser) =>
        parser.GetModule<SpellUsable>()!.Drifts.Any(drift => drift.SpellId == Spells.SolarBlades.FSLID.Value);

    [Fact]
    public async Task SolarBladesCastEarlyAfterAnOmnistrike_RecordsAReset()
    {
        var parser = await AnalyzeWithTalents([Talents.RisingSun],
            Cast(5_000, Spells.SolarBlades),
            Cast(6_000, Spells.Omnistrike),
            Cast(8_000, Spells.SolarBlades));

        var analyzer = parser.GetModule<RisingSunAnalyzer>()!;

        analyzer.OmnistrikeCasts.ShouldBe(1);
        analyzer.Resets.ShouldBe([new RisingSunReset(6_000, 8_000, 6_000)]);
        SolarBladesDrifted(parser).ShouldBeFalse();
    }

    [Fact]
    public async Task SolarBladesCastEarlyWithNoOmnistrike_RecordsNoResetAndDrifts()
    {
        var parser = await AnalyzeWithTalents([Talents.RisingSun],
            Cast(5_000, Spells.SolarBlades),
            Cast(8_000, Spells.SolarBlades));

        parser.GetModule<RisingSunAnalyzer>()!.Resets.ShouldBeEmpty();
        SolarBladesDrifted(parser).ShouldBeTrue();
    }

    [Fact]
    public async Task SolarBladesCastAfterItsCooldownEnded_RecordsNoReset()
    {
        var parser = await AnalyzeWithTalents([Talents.RisingSun],
            Cast(5_000, Spells.SolarBlades),
            Cast(6_000, Spells.Omnistrike),
            Cast(15_000, Spells.SolarBlades));

        parser.GetModule<RisingSunAnalyzer>()!.Resets.ShouldBeEmpty();
        SolarBladesDrifted(parser).ShouldBeFalse();
    }

    [Fact]
    public async Task AnOmnistrikeBeforeTheEarlierSolarBlades_DoesNotCarryPastIt()
    {
        var parser = await AnalyzeWithTalents([Talents.RisingSun],
            Cast(4_000, Spells.Omnistrike),
            Cast(5_000, Spells.SolarBlades),
            Cast(8_000, Spells.SolarBlades));

        parser.GetModule<RisingSunAnalyzer>()!.Resets.ShouldBeEmpty();
        SolarBladesDrifted(parser).ShouldBeTrue();
    }

    [Fact]
    public async Task WithoutTheTalent_RecordsNoReset()
    {
        var parser = await Analyze(
            Cast(5_000, Spells.SolarBlades),
            Cast(6_000, Spells.Omnistrike),
            Cast(8_000, Spells.SolarBlades));

        parser.GetModule<RisingSunAnalyzer>().ShouldBeNull();
        SolarBladesDrifted(parser).ShouldBeTrue();
    }
}
