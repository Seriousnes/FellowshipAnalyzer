using FellowshipAnalyzer.Core.Analysis.Normalizers;
using FellowshipAnalyzer.Core.Events;

using Shouldly;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis.Normalizers;

public sealed class CastLinkNormalizerTests
{
    private const int PlayerId = 7;
    private const int Bolt = 102;
    private const int Strike = 101;
    private const int Attack = 108;
    private const int Torrent = 103;

    [Fact]
    public void ACompletionOfTheSameAbility_LinksTheBeginCast()
    {
        var begin = BeginCast(1_000, Bolt);
        var completion = Cast(3_000, Bolt);

        Normalize(begin, completion);

        begin.CastEvent.ShouldBeSameAs(completion);
        begin.IsCancelled.ShouldBeFalse();
    }

    [Fact]
    public void ASecondBeginCastOfTheSameAbility_CancelsTheFirst()
    {
        var first = BeginCast(1_000, Bolt);
        var second = BeginCast(1_800, Bolt);
        var completion = Cast(3_800, Bolt);

        Normalize(first, second, completion);

        first.IsCancelled.ShouldBeTrue();
        first.CastEvent.ShouldBeNull();
        second.CastEvent.ShouldBeSameAs(completion);
        second.IsCancelled.ShouldBeFalse();
    }

    [Fact]
    public void ABeginCastOfAnotherAbility_CancelsThePendingCast()
    {
        var first = BeginCast(1_000, Bolt);
        var second = BeginCast(1_500, Strike);

        Normalize(first, second, Cast(3_000, Strike));

        first.IsCancelled.ShouldBeTrue();
        second.IsCancelled.ShouldBeFalse();
    }

    [Fact]
    public void AnAutoAttackOrInstantDuringACast_NeitherCancelsNorCompletesIt()
    {
        var begin = BeginCast(1_000, Bolt);
        var completion = Cast(3_000, Bolt);

        Normalize(begin, Cast(1_500, Attack), Cast(2_000, Strike, activation: true), completion);

        begin.IsCancelled.ShouldBeFalse();
        begin.CastEvent.ShouldBeSameAs(completion);
    }

    [Fact]
    public void AnActivationCastOfTheSameAbility_DoesNotCompleteABeginCast()
    {
        var begin = BeginCast(1_000, Bolt);

        Normalize(begin, Cast(1_200, Bolt, activation: true));

        begin.IsCancelled.ShouldBeTrue();
        begin.CastEvent.ShouldBeNull();
    }

    [Fact]
    public void AChannelOfAnotherAbility_CancelsThePendingCast()
    {
        var begin = BeginCast(1_000, Bolt);

        Normalize(begin, BeginChannel(1_500, Torrent));

        begin.IsCancelled.ShouldBeTrue();
    }

    [Fact]
    public void ABeginCastWithNoCompletionBeforeTheStreamEnds_IsCancelled()
    {
        var begin = BeginCast(1_000, Bolt);

        Normalize(begin);

        begin.IsCancelled.ShouldBeTrue();
    }

    private static void Normalize(params Event[] events) =>
        new CastLinkNormalizer().Normalize([.. events], PlayerId);

    private static BeginCastEvent BeginCast(int timestamp, int abilityId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = new Ability { FSLID = abilityId },
    };

    private static CastEvent Cast(int timestamp, int abilityId, bool activation = false) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Activation = activation,
        Ability = new Ability { FSLID = abilityId },
    };

    private static BeginChannelEvent BeginChannel(int timestamp, int abilityId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = new Ability { FSLID = abilityId },
    };
}
