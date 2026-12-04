using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Analysis.Normalizers;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

public sealed partial class CombatLogParserTests
{
    [Fact]
    public async Task Listener_ShouldPassOverACastWithAbilityIdZero()
    {
        var masterData = new ReportMasterDataService();
        masterData.Load(new ReportMasterData([new Ability { FSLID = 2, Name = "Spender" }], []));
        var emitter = new EventEmitter(NullLogger<EventEmitter>.Instance);
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(ILogger<EventEmitter>)).Returns(NullLogger<EventEmitter>.Instance);
        provider.GetService(typeof(ReportMasterDataService)).Returns(masterData);
        var owner = new TestCombatLogParser(
            emitter,
            provider,
            [typeof(SpellFilterProbeModule)],
            [typeof(DungeonBookendNormalizer), typeof(AbilityMasterDataNormalizer)]);
        var events = new List<Event>
        {
            new CastEvent { Timestamp = 100, SourceId = 7, TargetId = -1, AbilityGameId = 0, Activation = true },
            new CastEvent { Timestamp = 200, SourceId = 7, TargetId = 11, AbilityGameId = 2 },
        };

        await owner.Analyze(events, playerId: 7, dungeon: TestDungeon);

        Assert.Equal(1, owner.GetModule<SpellFilterProbeModule>()!.MatchedCastCount);
    }
}
