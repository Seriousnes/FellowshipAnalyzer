using FellowshipAnalyzer.Core.Common.Spells.Helena;

namespace FellowshipAnalyzer.Heroes.Helena.Modules;

public enum ToughnessBand
{
    Depleted,

    Level1,

    Level2,

    Level3,

    Level4,
}

public static class ToughnessBands
{
    public const double MaxToughnessStrengthScaler = TalentTuning.SecondWind.MaxToughnessStrengthScaler;

    public static List<ToughnessBand> All { get; } =
        [ToughnessBand.Depleted, ToughnessBand.Level1, ToughnessBand.Level2, ToughnessBand.Level3, ToughnessBand.Level4];

    public static ToughnessBand For(double shareOfMaximum) => shareOfMaximum switch
    {
        >= TalentTuning.SecondWind.LowerThresholdLevel4 => ToughnessBand.Level4,
        >= TalentTuning.SecondWind.LowerThresholdLevel3 => ToughnessBand.Level3,
        >= TalentTuning.SecondWind.LowerThresholdLevel2 => ToughnessBand.Level2,
        >= TalentTuning.SecondWind.LowerThresholdLevel1 => ToughnessBand.Level1,
        _ => ToughnessBand.Depleted,
    };

    public static double LowerThreshold(ToughnessBand band) => band switch
    {
        ToughnessBand.Level4 => TalentTuning.SecondWind.LowerThresholdLevel4,
        ToughnessBand.Level3 => TalentTuning.SecondWind.LowerThresholdLevel3,
        ToughnessBand.Level2 => TalentTuning.SecondWind.LowerThresholdLevel2,
        ToughnessBand.Level1 => TalentTuning.SecondWind.LowerThresholdLevel1,
        _ => 0,
    };

    public const double FrontLineDefenderIncrease =
        TalentTuning.FrontLineDefender.IncreasedDamageReduction_DamageReductionIncreasePerLevel;

    public static double DamageReduction(ToughnessBand band, bool frontLineDefender = false) => band switch
    {
        ToughnessBand.Level4 => TalentTuning.SecondWind.PhysicalDamageReductionLevel4 + (frontLineDefender ? FrontLineDefenderIncrease : 0),
        ToughnessBand.Level3 => TalentTuning.SecondWind.PhysicalDamageReductionLevel3 + (frontLineDefender ? FrontLineDefenderIncrease : 0),
        ToughnessBand.Level2 => TalentTuning.SecondWind.PhysicalDamageReductionLevel2 + (frontLineDefender ? FrontLineDefenderIncrease : 0),
        ToughnessBand.Level1 => TalentTuning.SecondWind.PhysicalDamageReductionLevel1 + (frontLineDefender ? FrontLineDefenderIncrease : 0),
        _ => 0,
    };

    public static double Ceiling(bool frontLineDefender) =>
        DamageReduction(ToughnessBand.Level4, frontLineDefender);

    public static double NominalGeneration(double strengthScaler) => strengthScaler / MaxToughnessStrengthScaler;
}
