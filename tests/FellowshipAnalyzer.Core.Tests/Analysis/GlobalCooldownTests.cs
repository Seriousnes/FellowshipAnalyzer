using FellowshipAnalyzer.Core.Analysis;
using FellowshipAnalyzer.Core.Analysis.Normalizers;
using FellowshipAnalyzer.Core.Common.Items;
using FellowshipAnalyzer.Core.Common.Spells;
using RimeSpells = FellowshipAnalyzer.Core.Common.Spells.Rime.Spells;
using FellowshipAnalyzer.Core.Events;
using FellowshipAnalyzer.Core.FellowshipLogs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Xunit;

namespace FellowshipAnalyzer.Core.Tests.Analysis;

public sealed class GlobalCooldownTests
{
    private const int PlayerId = 3;
    private const int EnemyId = 8;
    private const int TestSpellId = 42;
    private const int BrainFreezeSpellId = 1019;
    private const int ExportSpellId = 60;
    private const int AdditionalSpellId = 61;
    private const int ThirtyPercentHasteBuffId = 100;
    private const int OneAndAHalfHasteBuffId = 101;

    [Fact]
    public async Task Cast_WithGcdAbility_ShouldCreateGcdEvent()
    {
        var events = new List<Event>
        {
            CreateCast(1000, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events);

        var cast = parser.Events.OfType<CastEvent>().First();
        Assert.NotNull(cast.GlobalCooldown);
        Assert.Equal(1500, cast.GlobalCooldown!.Duration);
    }

    [Fact]
    public async Task Cast_WithNoGcdAbility_ShouldNotCreateGcdEvent()
    {
        var unknownSpellId = 999;
        var events = new List<Event>
        {
            CreateCast(1000, unknownSpellId),
        };

        var (parser, _) = await RunWithGcd(events);

        var cast = parser.Events.OfType<CastEvent>().First();
        Assert.Null(cast.GlobalCooldown);
    }

    [Fact]
    public async Task BeginChannel_WithGcdAbility_ShouldCreateGcdEvent()
    {
        var events = new List<Event>
        {
            CreateBeginChannel(1000, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events);

        var channel = parser.Events.OfType<BeginChannelEvent>().First();
        Assert.NotNull(channel.GlobalCooldown);
        Assert.Equal(1500, channel.GlobalCooldown!.Duration);
    }

    [Fact]
    public async Task CompletedHardCast_ShouldStartOneGcdAtBeginCast()
    {
        var events = new List<Event>
        {
            CreateBeginCast(1000, TestSpellId),
            CreateCast(3000, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var beginCast = parser.Events.OfType<BeginCastEvent>().Single();
        var cast = parser.Events.OfType<CastEvent>().Single();
        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Timestamp);
        Assert.Equal(1500, gcd.Duration);
        Assert.Same(gcd, beginCast.GlobalCooldown);
        Assert.Same(gcd, cast.GlobalCooldown);
    }

    [Fact]
    public async Task CancelledHardCast_ShouldKeepGcdFromBeginCast()
    {
        var events = new List<Event>
        {
            CreateBeginCast(1000, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var beginCast = parser.Events.OfType<BeginCastEvent>().Single();
        Assert.True(beginCast.IsCancelled);
        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Timestamp);
        Assert.Equal(1500, gcd.Duration);
        Assert.Same(gcd, beginCast.GlobalCooldown);
    }

    [Fact]
    public async Task InstantCast_ShouldStartGcdAtCast()
    {
        var events = new List<Event>
        {
            CreateCast(1000, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var cast = parser.Events.OfType<CastEvent>().Single();
        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Timestamp);
        Assert.Same(gcd, cast.GlobalCooldown);
    }

    [Fact]
    public async Task ActivationCast_WithNoDuplicate_ShouldTriggerGcd()
    {
        var events = new List<Event>
        {
            new CastEvent
            {
                Timestamp = 1000,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Activation = true,
                Ability = new Ability { FSLID = TestSpellId, Name = "Test Spell" },
            },
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var casts = parser.Events.OfType<CastEvent>().ToList();
        Assert.Single(casts);
        Assert.NotNull(casts[0].GlobalCooldown);
        Assert.Equal(1500, casts[0].GlobalCooldown!.Duration);
    }

    [Fact]
    public async Task ActivationCast_WithDuplicate_ShouldBeDropped()
    {
        var events = new List<Event>
        {
            new CastEvent
            {
                Timestamp = 1000,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Activation = true,
                Ability = new Ability { FSLID = TestSpellId, Name = "Test Spell" },
            },
            new CastEvent
            {
                Timestamp = 1000,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Activation = false,
                Ability = new Ability { FSLID = TestSpellId, Name = "Test Spell" },
            },
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var casts = parser.Events.OfType<CastEvent>().ToList();
        Assert.Single(casts);
        Assert.False(casts[0].Activation);
        Assert.NotNull(casts[0].GlobalCooldown);
    }

    [Fact]
    public async Task FakeActivationCast_ShouldBeDropped()
    {
        var events = new List<Event>
        {
            new CastEvent
            {
                Timestamp = 1000,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Activation = true,
                Fake = true,
                Ability = new Ability { FSLID = TestSpellId, Name = "Test Spell" },
            },
            new BeginCastEvent
            {
                Timestamp = 1000,
                SourceId = PlayerId,
                Ability = new Ability { FSLID = TestSpellId, Name = "Test Spell" },
            },
        };

        var (parser, _) = await RunWithGcd(events, includeNormalizer: true);

        var casts = parser.Events.OfType<CastEvent>().ToList();
        Assert.Empty(casts);
    }

    [Fact]
    public async Task ActivationCast_WithInterrupt_AtSameTimestamp_ShouldTriggerGcd()
    {
        var events = new List<Event>
        {
            new CastEvent
            {
                Timestamp = 1623565,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Activation = true,
                Ability = new Ability { FSLID = BrainFreezeSpellId, Name = "Brain Freeze" },
            },
            new RemoveDebuffEvent
            {
                Timestamp = 1623565,
                SourceId = PlayerId,
                TargetId = PlayerId,
                Ability = new Ability { FSLID = 1000001, Name = "Mounted" },
            },
            new InterruptEvent
            {
                Timestamp = 1623565,
                SourceId = PlayerId,
                TargetId = EnemyId,
                Ability = new Ability { FSLID = BrainFreezeSpellId, Name = "Brain Freeze" },
                ExtraAbility = new Ability { FSLID = 734, Name = "Shattering Barrier" },
            },
        };

        var (parser, _) = await RunWithGcd(
            events,
            includeNormalizer: true,
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = BrainFreezeSpellId, Name = "Brain Freeze" },
                Category = SpellCategory.Utility,
                Gcd = new GcdInfo { Base = 1500.0 },
            }));

        var casts = parser.Events.OfType<CastEvent>().ToList();
        Assert.Single(casts);
        Assert.NotNull(casts[0].GlobalCooldown);
    }

    [Fact]
    public async Task OverlappingCasts_ShouldStillCreateGcdEvents()
    {
        var events = new List<Event>
        {
            CreateCast(1000, TestSpellId),
            CreateCast(1200, TestSpellId),
        };

        var (parser, _) = await RunWithGcd(events);

        var casts = parser.Events.OfType<CastEvent>().ToList();
        Assert.Equal(2, casts.Count);
        Assert.NotNull(casts[0].GlobalCooldown);
        Assert.NotNull(casts[1].GlobalCooldown);
    }

    [Fact]
    public async Task Cast_WithStaticGcd_ShouldUseStaticDuration()
    {
        var staticSpellId = 50;
        var events = new List<Event>
        {
            CreateCast(1000, staticSpellId),
        };

        var (parser, _) = await RunWithGcd(events, configureAbilities: a =>
            a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = staticSpellId, Name = "Static Spell" },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo { Static = 1000.0 },
            }));

        var cast = parser.Events.OfType<CastEvent>().First();
        Assert.NotNull(cast.GlobalCooldown);
        Assert.Equal(1000, cast.GlobalCooldown!.Duration);
    }

    [Theory]
    [InlineData(1.5, true, null, 1500)]
    [InlineData(1.5, true, ThirtyPercentHasteBuffId, 1154)]
    [InlineData(1.0, false, ThirtyPercentHasteBuffId, 1000)]
    [InlineData(1.0, true, ThirtyPercentHasteBuffId, 769)]
    [InlineData(1.5, true, OneAndAHalfHasteBuffId, 600)]
    public async Task Cast_WithExportGlobalCooldown_ShouldScaleOnlyWhereHasteApplies(
        double seconds, bool scalesWithHaste, int? hasteBuffId, int expectedMs)
    {
        List<Event> events = [];
        if (hasteBuffId is { } buffId) events.Add(CreateApplyBuff(500, buffId));
        events.Add(CreateCast(1000, ExportSpellId));

        var (parser, _) = await RunWithGcd(events, configureAbilities: a => a.AddSpell(new SpellbookAbility
        {
            PrimarySpell = new Spell
            {
                Id = ExportSpellId,
                Name = "Export Spell",
                GlobalCooldown = seconds,
                GlobalCooldownScalesWithHaste = scalesWithHaste,
            },
            Category = SpellCategory.Rotational,
        }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(expectedMs, gcd.Duration);
    }

    [Fact]
    public async Task Cast_WithNoExportGlobalCooldownAndNoGcd_ShouldNotCreateGcdEvent()
    {
        var (parser, _) = await RunWithGcd([CreateCast(1000, ExportSpellId)], configureAbilities: a => a.AddSpell(new SpellbookAbility
        {
            PrimarySpell = new Spell { Id = ExportSpellId, Name = "Export Spell" },
            Category = SpellCategory.Rotational,
        }));

        Assert.Empty(parser.Events.OfType<GlobalCooldownEvent>());
    }

    [Fact]
    public async Task Cast_WithGcdInfo_ShouldReplaceTheExportValues()
    {
        var (parser, _) = await RunWithGcd(
            [CreateApplyBuff(500, ThirtyPercentHasteBuffId), CreateCast(1000, ExportSpellId)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell
                {
                    Id = ExportSpellId,
                    Name = "Export Spell",
                    GlobalCooldown = 1.5,
                    GlobalCooldownScalesWithHaste = true,
                },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo { Static = 1000.0 },
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Duration);
    }

    [Fact]
    public async Task Cast_WithGcdInfoBaseAndMinimum_ShouldApplyTheMinimum()
    {
        var (parser, _) = await RunWithGcd(
            [CreateApplyBuff(500, OneAndAHalfHasteBuffId), CreateCast(1000, ExportSpellId)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = ExportSpellId, Name = "Export Spell" },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo { Base = 1500.0, Minimum = 750.0 },
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(750, gcd.Duration);
    }

    [Fact]
    public async Task Cast_WithGcdInfoBaseAndNoMinimum_ShouldApplyNoFloor()
    {
        var (parser, _) = await RunWithGcd(
            [CreateApplyBuff(500, OneAndAHalfHasteBuffId), CreateCast(1000, ExportSpellId)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = ExportSpellId, Name = "Export Spell" },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo { Base = 1500.0 },
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(600, gcd.Duration);
    }

    [Fact]
    public async Task Cast_WithEmptyGcdInfo_ShouldThrowNamingTheSpell()
    {
        var (_, gcd) = await RunWithGcd(
            [],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = ExportSpellId, Name = "Export Spell" },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo(),
            }));

        var exception = Assert.Throws<InvalidOperationException>(() => gcd.GetGcdDuration(ExportSpellId));
        Assert.Contains("Export Spell", exception.Message);
    }

    [Fact]
    public async Task Cast_OfAnAdditionalSpell_ShouldUseThatSpellsGlobalCooldown()
    {
        var (parser, _) = await RunWithGcd(
            [CreateApplyBuff(500, ThirtyPercentHasteBuffId), CreateCast(1000, AdditionalSpellId)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell
                {
                    Id = ExportSpellId,
                    Name = "Export Spell",
                    GlobalCooldown = 1.5,
                    GlobalCooldownScalesWithHaste = true,
                },
                AdditionalSpells =
                [
                    new Spell
                    {
                        Id = AdditionalSpellId,
                        Name = "Additional Spell",
                        GlobalCooldown = 1.0,
                        GlobalCooldownScalesWithHaste = false,
                    },
                ],
                Category = SpellCategory.Rotational,
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Duration);
    }

    [Fact]
    public async Task CompletedHardCast_ShouldReadHasteAtBeginCast()
    {
        var (parser, _) = await RunWithGcd(
            [
                CreateBeginCast(1000, ExportSpellId),
                CreateApplyBuff(1200, ThirtyPercentHasteBuffId),
                CreateCast(3000, ExportSpellId),
            ],
            includeNormalizer: true,
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell
                {
                    Id = ExportSpellId,
                    Name = "Export Spell",
                    CastDuration = 2.0,
                    GlobalCooldown = 1.5,
                    GlobalCooldownScalesWithHaste = true,
                },
                Category = SpellCategory.Rotational,
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Timestamp);
        Assert.Equal(1500, gcd.Duration);
    }

    [Theory]
    [InlineData(null, 1500)]
    [InlineData(ThirtyPercentHasteBuffId, 1154)]
    public async Task Cast_OfAWeaponAbilityAbsentFromTheSpellbook_ShouldUseTheExportGlobalCooldown(int? hasteBuffId, int expectedMs)
    {
        List<Event> events = [];
        if (hasteBuffId is { } buffId) events.Add(CreateApplyBuff(500, buffId));
        events.Add(CreateCast(1000, Items.FatedStrike.FSLID));

        var (parser, _) = await RunWithGcd(events);

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(expectedMs, gcd.Duration);
    }

    [Fact]
    public async Task Cast_OfAWeaponAbilityWithNoExportGlobalCooldown_ShouldNotCreateGcdEvent()
    {
        var (parser, _) = await RunWithGcd([CreateCast(1000, Items.SahrilAegis.FSLID)]);

        Assert.Empty(parser.Events.OfType<GlobalCooldownEvent>());
    }

    [Fact]
    public async Task Cast_OfARelicAbilityWithAnExportGlobalCooldown_ShouldCreateGcdEvent()
    {
        var (parser, _) = await RunWithGcd([CreateCast(1000, Items.Revive.FSLID)]);

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1500, gcd.Duration);
    }

    [Fact]
    public async Task Cast_OfARelicAbilityWithNoExportGlobalCooldown_ShouldNotCreateGcdEvent()
    {
        var (parser, _) = await RunWithGcd([CreateCast(1000, Items.MajorInvisibility.FSLID)]);

        Assert.Empty(parser.Events.OfType<GlobalCooldownEvent>());
    }

    [Fact]
    public async Task Cast_OfAWeaponAbilityInTheSpellbook_ShouldUseTheSpellbookGcd()
    {
        var (parser, _) = await RunWithGcd(
            [CreateCast(1000, Items.FatedStrike.FSLID)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = Items.FatedStrike,
                Category = SpellCategory.Cooldowns,
                Gcd = new GcdInfo { Static = 1000.0 },
            }));

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(1000, gcd.Duration);
    }

    [Fact]
    public async Task Cast_OfAWeaponAbilityWithASpellbookEntryWithNoGlobalCooldown_ShouldNotCreateGcdEvent()
    {
        var (parser, _) = await RunWithGcd(
            [CreateCast(1000, Items.FatedStrike.FSLID)],
            configureAbilities: a => a.AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = Items.FatedStrike.Id, Name = Items.FatedStrike.Name },
                Category = SpellCategory.Cooldowns,
            }));

        Assert.Empty(parser.Events.OfType<GlobalCooldownEvent>());
    }

    [Fact]
    public async Task Cast_OfAHeroAbilityAbsentFromTheSpellbook_ShouldNotCreateGcdEvent()
    {
        Assert.NotNull(RimeSpells.FrostBolt.GlobalCooldown);

        var (parser, _) = await RunWithGcd([CreateCast(1000, RimeSpells.FrostBolt.FSLID)]);

        Assert.Empty(parser.Events.OfType<GlobalCooldownEvent>());
    }

    [Fact]
    public async Task Cast_OfAWeaponAbilityAbsentFromTheSpellbook_ShouldNameTheGcdEventAfterTheAbility()
    {
        var (parser, _) = await RunWithGcd([CreateCast(1000, Items.FatedStrike.FSLID)]);

        var gcd = Assert.Single(parser.Events.OfType<GlobalCooldownEvent>());
        Assert.Equal(Items.FatedStrike.Name, gcd.Ability.Name);
    }

    private static ApplyBuffEvent CreateApplyBuff(int timestamp, int spellId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = PlayerId,
        Ability = new Ability { FSLID = spellId, Name = $"Buff {spellId}" },
    };

    private static async Task<(TestCombatLogParser parser, GlobalCooldown gcd)> RunWithGcd(
        List<Event>? events = null,
        bool includeNormalizer = false,
        Action<TestAbilities>? configureAbilities = null)
    {
        Type[] moduleTypes = [typeof(TestAbilities), typeof(StatTracker), typeof(HasteBuffRegistrar), typeof(Haste), typeof(DebugAnnotations), typeof(GlobalCooldown)];
        Type[] normalizerTypes = includeNormalizer ? [typeof(CastLinkNormalizer)] : [];

        var parser = CreateCombatLogParser(moduleTypes, normalizerTypes, configureAbilities);
        await parser.Analyze(events ?? [], PlayerId, dungeon: new ReportDungeon(0, "", 0, null, 0, 0, null, null, null));

        var gcd = parser.GetModule<GlobalCooldown>()!;
        return (parser, gcd);
    }

    private static TestCombatLogParser CreateCombatLogParser(
        Type[] moduleTypes,
        Type[] normalizerTypes,
        Action<TestAbilities>? configureAbilities)
    {
        var emitter = new EventEmitter(NullLogger<EventEmitter>.Instance);
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(ILogger<EventEmitter>)).Returns(NullLogger<EventEmitter>.Instance);
        provider.GetService(typeof(TestAbilityConfiguration)).Returns(new TestAbilityConfiguration(configureAbilities));
        return new TestCombatLogParser(emitter, provider, moduleTypes, normalizerTypes);
    }

    internal sealed class TestCombatLogParser(
        EventEmitter emitter,
        IServiceProvider provider,
        Type[] moduleTypes,
        Type[] normalizerTypes)
        : CombatLogParser(emitter, provider)
    {
        protected override Type[] GetModuleTypes() => moduleTypes;
        protected override Type[] GetNormalizerTypes() => normalizerTypes;

        protected override object? CreateInstance(Type type)
        {
            if (type == typeof(TestAbilities))
                return new TestAbilities((TestAbilityConfiguration)Provider.GetService(typeof(TestAbilityConfiguration))!);
            if (type == typeof(HasteBuffRegistrar))
                return new HasteBuffRegistrar((StatTracker)ResolveAnalysisModule(typeof(StatTracker)));
            return base.CreateInstance(type);
        }
    }

    internal sealed class HasteBuffRegistrar : Module
    {
        public HasteBuffRegistrar(StatTracker statTracker)
        {
            statTracker.AddPercentageBuff(ThirtyPercentHasteBuffId, new StatPercentageBuff { Haste = 0.3 });
            statTracker.AddPercentageBuff(OneAndAHalfHasteBuffId, new StatPercentageBuff { Haste = 1.5 });
        }
    }

    internal sealed record TestAbilityConfiguration(Action<TestAbilities>? Configure);

    internal class TestAbilities : Abilities
    {
        private readonly List<SpellbookAbility> _spells = [];

        public TestAbilities(TestAbilityConfiguration configuration)
        {
            AddSpell(new SpellbookAbility
            {
                PrimarySpell = new Spell { Id = TestSpellId, Name = "Test Spell" },
                Category = SpellCategory.Rotational,
                Gcd = new GcdInfo { Base = 1500.0 },
            });
            configuration.Configure?.Invoke(this);
        }

        public void AddSpell(SpellbookAbility spell) => _spells.Add(spell);
        public override IEnumerable<SpellbookAbility> Spellbook() => _spells;
    }

    private static CastEvent CreateCast(int timestamp, int spellId, bool activation = false) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        TargetId = EnemyId,
        Ability = new Ability { FSLID = spellId, Name = $"Spell {spellId}" },
        Activation = activation,
    };

    private static BeginCastEvent CreateBeginCast(int timestamp, int spellId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = new Ability { FSLID = spellId, Name = $"Spell {spellId}" },
    };

    private static BeginChannelEvent CreateBeginChannel(int timestamp, int spellId) => new()
    {
        Timestamp = timestamp,
        SourceId = PlayerId,
        Ability = new Ability { FSLID = spellId, Name = $"Spell {spellId}" },
    };
}
