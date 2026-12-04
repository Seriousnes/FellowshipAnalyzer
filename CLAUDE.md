# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Critical

### Comments
- **IMPORTANT** - Never include comments referencing design docs or plan points. Comments are reserved exclusively for API/usage notes.
- **Never** add inline comments or comments within methods for any reason.

### Game data facts
- **IMPORTANT** - The `fellowship-codex` MCP server is the source of truth for game data: ids, items, abilities, effects, talents, costs, cooldowns, durations and which hero an item belongs to. Before stating or acting on a game-data fact, look it up there first. This applies to every agent and subagent.
- Pass `hero` to `get_entity` when an id can read differently per hero. Legendary and weapon item ids, such as 5898-5900 and 5986, are shared across heroes, and each hero reads that id as their own item.
- Do not argue with the codex or route around it. Local logs, the raw-report corpus, guesses and older exports do not override it. Local logs are often from an earlier patch. If the codex contradicts another source, follow the codex and report the contradiction once. Do not re-litigate it.

### Changelog entries
- **IMPORTANT** - Every change to `src/FellowshipAnalyzer.Core/` or to a hero project needs a changelog entry in the same branch, or CI's `Check changelog` job (`.github/scripts/check-changelog.sh`) fails the PR.
  - A change to `src/FellowshipAnalyzer.Core/` adds an entry to `src/FellowshipAnalyzer.Core/Analysis/CoreChangelog.razor`.
  - A change to `src/Heroes/FellowshipAnalyzer.Heroes.{Hero}/` adds an entry to that hero's `Changelog.razor`. A `CoreChangelog.razor` entry also satisfies the check.
  - This applies to every agent and subagent that commits.
- An entry is one or two short sentences that state what changed for the player. It has no rationale and no implementation detail.
- An entry names spells, talents and items through `<SpellLink Spell="..." />` and `<ItemLink Item="@..." />`, never as raw text. A legendary takes `<ItemLink Item="@Legendaries.X" />`, because every hero has the same three legendary item ids.
- An entry is dated with the day of the change and credits the contributor, for example `Change(new(2026, 10, 23), @<text>...</text>, Seriousnes)`.

## Project

FellowshipAnalyzer parses and analyzes combat logs from the online RPG "Fellowship". Logs are uploaded to fellowshiplogs.com; this app calls the Fellowship Logs GraphQL API, runs hero-specific analyzers over combat events, and renders guide/statistics views.

- C# 14 / .NET 10. The product app is a standalone Blazor WebAssembly client that runs the whole analysis pipeline in the browser.
- Release WASM builds set `RunAOTCompilation`, so download size matters. See "Size discipline" below.
- Local orchestration via .NET Aspire (`FellowshipAnalyzer.AppHost`): dev API, static host for the WASM client, and an Azure Storage emulator.
- See [.claude/instructions/FellowshipAnalyzer-Architecture-Overview.md](.claude/instructions/FellowshipAnalyzer-Architecture-Overview.md) for the full analysis pipeline.
- See [CombatMechanics.md](CombatMechanics.md) for in-game combat mechanics relevant to analyzer work.

The local API requires Fellowship Logs credentials on the **DevApi** project (Aspire does not forward AppHost user secrets to children):

```powershell
dotnet user-secrets set "FellowshipLogs:ClientId" "..." --project src/FellowshipAnalyzer/FellowshipAnalyzer.DevApi
dotnet user-secrets set "FellowshipLogs:ClientSecret" "..." --project src/FellowshipAnalyzer/FellowshipAnalyzer.DevApi
```

AppHost pins DevHost to its `http` launch profile, so the app is at `http://fellowshipanalyzer.dev.localhost:5120`. Aspire assigns the API port at runtime; take it from the Aspire dashboard. The client reaches the API through DevHost's `/api` reverse proxy and Aspire service discovery.

## Architecture

Per-report, per-hero analysis pipeline:

```
FellowshipLogs GraphQL JSON (player events, plus the dungeon death stream merged in by EventStreamMerger)
  → event deserialization (polymorphic on Event)
  → CombatLogParser.Analyze
  → IEventNormalizer passes in Priority order (bookend pulls, rescale resources, attach master data, link casts)
  → dungeon-lifetime modules constructed; RegisterSubscriptions() wires their [On<TEvent>] handlers
  → EventEmitter dispatches; PullStartEvent / PullEndEvent open and close each pull,
    constructing a fresh set of [ForPull] analyzers per pull and retaining them afterwards
  → modules and analyzers expose derived metrics as computed get-only properties over retained state
  → HeroAnalysisResult → Razor guide and statistics components
```

**Hero parser pattern** - small and declarative; the source generator emits the rest:

```csharp
[HeroAnalyzer(HeroName.Ardeos)]
[AddModule<Abilities>]
[AddAnalyzer<CinderEmberTracker>]
[AddAnalyzer<WildfireComboAnalyzer>]
[AddAnalyzer<SearingBlazeSpreadAnalyzer>]
[AddAnalyzer<SearingBlazeUptimeAnalyzer>]
public sealed partial class ArdeosCombatLogParser : CombatLogParser
{
    public override Type? GuideComponent => typeof(ArdeosGuide);
}
```

The generator emits the constructor, strongly-typed module properties (for example `.CinderEmberTracker`), the per-surface `PullAnalyzer<T>` lists, `GetModuleTypes()`, `GetNormalizerTypes()`, and an `AddArdeosAnalysis()` DI extension. `AddFellowshipHeroAnalysis()` in the client is generated from the `[GenerateHeroManifest]` marker and calls every hero's `Add{Hero}Analysis()`, so a new hero is picked up by adding its project reference. Keep it reflection-free.

**Module and analyzer lifecycle**
- `[AddAnalyzer<T>]` registers every type that subscribes to events, which is every `Analyzer`. `[AddModule<T>]` and `[AddState<T>]` register everything that is not one, and are exact synonyms.
- `[ForPull(PullKind.Single | PullKind.Multi, Boss = PullBoss.Boss)]` declared directly on the registered type is the only thing that decides lifetime. With it, a fresh instance is constructed for each matching pull and retained on the pull read surfaces; without it, one instance serves the whole report and is reachable through the generated `Parser.{Name}` accessor. It is valid only on a concrete `Analyzer`: an abstract base declares the shape, each concrete subclass its own filter.
- Subscribe with `[On<TEvent>(By = Actor.Player, Spell = ...)]` on handler methods; the generator wires each into `EventEmitter` with inlined predicates. Any other setup goes in the constructor.
- Accumulate during dispatch and expose results as get-only computed properties over retained state. An analyzer reads its own `Pull` property.
- Modules are constructed by a generator-emitted factory. `Owner` is assigned by the parser afterwards, so do **not** accept `CombatLogParser` in a module constructor. Declare a sibling-module dependency with `[Dependency<T>]` and read the generated accessor.
- Gate a module on a talent with `[RequiresTalent(ArdeosTalents.RollingFlames)]`, using the generated `{Hero}Talents` constants.
- Order modules relative to each other with `[Before<T>]` / `[After<T>]`. The guarantee is pairwise only: `[After<SpellUsable>]` means `SpellUsable` has seen the event by the time this module does, and nothing more. Modules with no constraint between them run in no guaranteed order. `Priority` is a design-time `virtual` override, not something the parser assigns.
- Razor reads analyzer instances directly: `Parser.SearingBlazeAnalyzers` for the cross-pull list, `Parser.For(pull).{Surface}` or `pull.{Surface}` for a single pull. Share a surface across pull shapes with a marker interface deriving from `IAnalyzerSurface`.
- A module contributes a statistics card by overriding `StatisticsComponentType => typeof(SomeStatistics)`; the parser collects those into `HeroAnalysisResult.Statistics` and the report page renders each with the module cascaded in.
- **Never** add a project reference between two hero projects. If two heroes share behavior, move it into Core.

**Spell data** - `data/spelldb.json` is produced offline by `FellowshipAnalyzer.SpellData` and turned into per-hero `Spells` registries by the source generator. Curate `data/overrides.json` (via SpellStudio or by hand) and rerun `rebuild-spelldb` rather than editing generated registries. Per-hero `Talents` classes and the `{Hero}Talents` id constants are generated from the same file's `talents` section, which the merge builds by joining each `talent-slot` record to the talent it names, so only the slot supplies the hero. `data/overrides.json`'s `talents` section gives a talent its `uniqueTalentId`, and `Talent.UniqueTalentId` is the native id a combat log has for that talent where it differs from the export id. Spell ids are `FSLID` values, which offset effect, talent, and weapon ids into their own million-ranges.

The merge reads the highest-numbered `data/v*` export folder (`entities.jsonl` plus `settings.json`). A hero's kit is every ability record whose `heroes` array names that hero; an effect joins that ability through `partOf` and takes its member name from the ability's member name plus its `role`. An effect with a `partOf` but no `role` is not generated and belongs in `data/overrides.json`. The export is read through the `FellowshipAnalyzer.Codex.SDK` package, which supplies the document shape for every `$type`; nothing hand-parses `entities.jsonl`. Icons come from the export too, keyed by kind and native id, and name `.png` files. The codex CDN serves every texture under `/ui` with the size in the file name, so `Codex.IconUrl` writes that name and drops any directory the icon carries. A texture drawn once per rarity rung is addressed by a name ending in the rung's stored name (`-champion` for the rung printed as Heroic), which `data/spelldb.json`'s `rarities` map supplies. Item and gem textures the build shares across every rung keep their bare name; `spelldb.json`'s `texturesSharedAcrossRungs` list names them, and `ItemTexture.IsDrawnPerRung` reads that list, so a texture the export has never declared reads as drawn per rung. An entity the export gives no texture for takes its icon from `data/overrides.json`. Fellowship Logs writes every augmentation on an item in one `traits` list, so `spelldb.json`'s `augmentations` map gives each augmentation id its entity type and its item modifier slot, and the generated `Augmentations.TypeOf` and `Augmentations.ModifierOf` read that map. An ability the export lists in a talent's or legendary's `cooldownHasteGrantedBy` has a `chargeGrant` on its spell, and `Abilities` applies its charges and Haste placement for a player who holds the grant. An ability with `AbilityType.Interrupt` in the export's `abilityTags` and a part effect in the `Interrupt` role has `interruptsSpell` on its spell, and `InterruptAnalyzer` reads `Spell.InterruptsSpell`.

An ability's cooldown scaling is `Spell.CooldownScaling`, from the export's `cooldownDurationScalesOff` and `cooldownTimeRateScalesOff`. An ability's global cooldown is `Spell.GlobalCooldown` and `Spell.GlobalCooldownScalesWithHaste`, from the export's `globalCooldown` and `globalCooldownScalesWithHaste`; `SpellbookAbility.Gcd` is the one place a spellbook states a global cooldown differing from the export, and no hero spellbook sets it. `spelldb.json`'s `effects` section gives each effect's Haste and cooldown modifiers, duration and Cooldown Acceleration changes through the generated `EffectData`; `ratingCurves` gives the rating conversion through `RatingCurves`; `tuning` gives every tuning row through `SpellTuning`, `TalentTuning`, `LegendaryTuning` and `GlyphTuning`. A hero module reads a cooldown, charge, Haste or global-cooldown figure from those classes.

## Size discipline (Blazor WASM + AOT)

Every dependency in Core, Core.Contracts, the client, or a hero project is downloaded by the browser and AOT-compiled. Before adding a `PackageReference`:

- Ask whether it must run in the browser. Server-only deps belong in the API, AppHost, or dev-host projects.
- Prefer framework APIs and small helpers over utility libraries.

Package versions are **centrally managed** via layered `Directory.Packages.props` files (root enables CPM; `src/`, `src/Heroes/`, `tests/`, and `src/FellowshipAnalyzer.Tools/` each own their version sets). Project files use versionless `PackageReference` entries.