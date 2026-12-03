using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Heroes.Xavian.Analysis;
using FellowshipAnalyzer.Heroes.Xavian.Modules;

using Shouldly;

using Xunit;

using Spells = FellowshipAnalyzer.Core.Common.Spells.Xavian.Spells;
using Talents = FellowshipAnalyzer.Core.Common.Spells.Xavian.Talents;

using static FellowshipAnalyzer.Heroes.Xavian.Tests.Analysis.XavianAnalysisFixture;

namespace FellowshipAnalyzer.Heroes.Xavian.Tests.Analysis;

public sealed class GoldenHourAnalyzerTests
{
    private static bool OmnistrikeDrifted(XavianCombatLogParser parser) =>
        parser.GetModule<SpellUsable>()!.Drifts.Any(drift => drift.SpellId == Spells.Omnistrike.FSLID.Value);

    [Fact]
    public async Task AProcWhileOmnistrikeIsOnCooldown_ResetsTheCooldown()
    {
        var parser = await AnalyzeWithTalents([Talents.GoldenHour],
            Cast(5_000, Spells.Omnistrike),
            ApplyBuff(6_000, Spells.GoldenHour),
            Cast(7_000, Spells.Omnistrike));

        var analyzer = parser.GetModule<GoldenHourAnalyzer>()!;

        analyzer.Procs.ShouldBe(1);
        analyzer.Resets.ShouldBe(1);
        OmnistrikeDrifted(parser).ShouldBeFalse();
    }

    [Fact]
    public async Task ARefreshedEffect_ResetsTheCooldownToo()
    {
        var parser = await AnalyzeWithTalents([Talents.GoldenHour],
            ApplyBuff(2_000, Spells.GoldenHour),
            Cast(5_000, Spells.Omnistrike),
            RefreshBuff(6_000, Spells.GoldenHour),
            Cast(7_000, Spells.Omnistrike));

        var analyzer = parser.GetModule<GoldenHourAnalyzer>()!;

        analyzer.Procs.ShouldBe(2);
        analyzer.Resets.ShouldBe(1);
        OmnistrikeDrifted(parser).ShouldBeFalse();
    }

    [Fact]
    public async Task AProcWithOmnistrikeAvailable_CountsAProcAndNoReset()
    {
        var parser = await AnalyzeWithTalents([Talents.GoldenHour], ApplyBuff(6_000, Spells.GoldenHour));

        var analyzer = parser.GetModule<GoldenHourAnalyzer>()!;

        analyzer.Procs.ShouldBe(1);
        analyzer.Resets.ShouldBe(0);
    }

    [Fact]
    public async Task WithoutTheTalent_OmnistrikeStaysOnCooldown()
    {
        var parser = await Analyze(
            Cast(5_000, Spells.Omnistrike),
            ApplyBuff(6_000, Spells.GoldenHour),
            Cast(7_000, Spells.Omnistrike));

        parser.GetModule<GoldenHourAnalyzer>().ShouldBeNull();
        OmnistrikeDrifted(parser).ShouldBeTrue();
    }
}
