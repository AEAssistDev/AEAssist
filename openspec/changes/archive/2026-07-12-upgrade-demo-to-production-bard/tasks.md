## 1. Baseline And ABI Migration

- [x] 1.1 Capture the current Contracts ABI major, public API reflection snapshot, package output layout, production frame fallback behavior, Demo decisions, execution ordering, performance profile, and reload/ALC root counts as checked-in baseline tests or reports.
- [x] 1.2 Remove or simplify existing security-only loader code for path safety/containment, forbidden assembly or reference scanning, callback target ALC ownership checks, package or entry identity defense beyond stable app identity consistency, hostile callback-result validation, and security-only package-value redaction; update or delete the corresponding tests before extending the direct internal DLL loader.
- [x] 1.3 Add failing public-surface tests for the new pure-value ABI: `Ms` time suffixes with monotonic `long` values, finite yalms/radians, explicit availability, stable invocation identities, catalog-backed actions, versioned gauges, bounded history, dynamic Plans, and priority requests.
- [x] 1.4 Choose and apply the next Contracts ABI major and matching assembly/package version policy; update package entry ABI identity and loader shared Contracts type identity, and verify an old-major candidate is rejected with a closed ABI diagnostic while the live publication remains unchanged.
- [x] 1.5 Replace the old callback and DTO signatures in Contracts in one breaking migration, remove superseded ambiguous fields/static Plan forms without compatibility overloads, and make `dotnet build src/AEAssist4.CombatRoutine.Contracts` plus the public-surface tests pass.
- [x] 1.6 Write an old-to-new ABI migration table covering every renamed/removed field, unit, availability rule, callback context, target, intent, Plan, and execution-history semantic for later author documentation.

## 2. Direct Internal DLL Loading And Callback Correctness

- [x] 2.1 Define the stable declaration identities needed by app logic for resolver, command, Plan, Plan step, priority-request source, hotkey, and timeline registrations, with current `SessionId`, execution epoch, and host-issued activation/request identities where lifecycle correlation requires them.
- [x] 2.2 During private candidate preparation, verify shared Contracts ABI/type identity, the required package entry and rotation declaration shape, stable package/rotation identity consistency, required declarations, kind-local duplicate keys, catalog validity, and configured capacities; reject the complete directory on correctness failure.
- [x] 2.3 Pass the declared invocation identity through resolver, named command, dynamic Plan step, lifecycle, BattleUpdate, execution-event, hotkey, and timeline flows, and use session/epoch/activation identity only to correlate app-owned state and prevent work from surviving its lifecycle.
- [x] 2.4 Implement per-declaration callback fault containment: resolver continue/disable, Plan activation abort, command rejection, Enter selection failure with one Exit attempt, BattleUpdate disable-until-reload, and non-disruptive Reset/Exit/execution-event failure.
- [x] 2.5 Make publication and close ownership transactional and idempotent so a failed candidate leaves every old callback/publication intact and a successful replacement blocks new leases before draining callbacks and releasing package values.
- [x] 2.6 Add direct-loader tests for Contracts ABI/type identity, missing or malformed required entry/declaration shape, stable package/rotation identity disagreement, duplicate declarations, capacity overflow, reused delegates under distinct keys, every callback exception policy, immutable atomic publication, failed make-before-break replacement, successful session isolation, and collectible unload.

## 3. Action Catalog And Atomic Sampling

- [x] 3.1 Add immutable catalog DTOs and fluent declarations for stable action keys, canonical spell/item identity, GCD/oGCD/Item/Potion/Virtual kind, target compatibility, and replacement-resolution requirement.
- [x] 3.2 Compile and deep-freeze catalogs during candidate preparation, deduplicate runtime sampler identities, validate key/ID/kind conflicts and fixed profile capacity, and reject the whole package-directory candidate on failure.
- [x] 3.3 Implement selected-rotation sampler subscriptions and atomically swap frozen rotation snapshot, callback registry view, catalog, and sampler generation at the execution-phase boundary.
- [x] 3.4 Publish per-catalog-entry availability, canonical and resolved identities, unlock/level, usability, cooldown duration/remaining, charges and next-charge time, cast/animation facts, recast group, range, and target compatibility without optimistic defaults.
- [x] 3.5 Derive recent-use evidence separately from bounded Submitted and Confirmed history; never count an unconfirmed submission as a confirmed use.
- [x] 3.6 Test over-capacity and invalid catalog rollback, multi-rotation selection, reload add/remove actions, replacement identity changes, unavailable action sources, and first-frame catalog/sampler generation consistency.

## 4. Truthful CombatFrame And MemApi Sources

- [x] 4.1 Redesign `CombatFrame` partitions as read-only Contracts values with explicit Available/Partial/Unavailable state, nullable field-level absence, fixed nonzero capacities, stable overflow counters, and no zero/boolean/empty-collection substitutes for unknown sources.
- [x] 4.2 Extend player, current-target, entity/enemy, and party MemApi snapshot sources with coherent runtime identity, job/level, HP/MP, finite position/facing/hitbox, movement/cast/death/combat/targetability/hostility, party slot, and readable-no-target semantics.
- [x] 4.3 Add source-aware bounded status sampling with status identity, owner/source `ObjectId`, target, stacks, and remaining milliseconds; verify owned and foreign copies of the same status remain distinguishable.
- [x] 4.4 Add a versioned closed job-gauge union and coherent BRD MemApi source for active song/None, song remaining milliseconds, repertoire, Soul Voice, and coda slots; reject job mismatch, unknown schema, torn reads, and out-of-range values as unavailable.
- [x] 4.5 Add encounter MemApi sources for real combat state/elapsed time, countdown, territory, content/duty and duty state, weather, PvP, high-end, and sync facts with per-field availability and no guessed encounter identity.
- [x] 4.6 Build one continuous, stably ordered `CombatEventBatch` per Update from request/effect/cast/status/cancel/reject observations, preserving source gaps as Partial and suppressing only true transport duplicates.
- [x] 4.7 Build same-cutoff bounded execution history for Submitted, Confirmed, Rejected, TimedOut, and Cancelled records with attempt/request/action/item/actor/frozen-target/time/evidence identities and explicit overflow/loss.
- [x] 4.8 Enforce one sampling cutoff using batch reads, generations, or bounded retry so no partition mixes generations; ensure job, territory, and runtime-session changes invalidate prior gauge/entity/status truth.
- [x] 4.9 Add production frame tests for every available/partial/unavailable distinction, no-current-target versus source failure, empty-readable collections, BRD torn reads/ranges, event ordering/gaps, history confirmation, overflow retention, and frame callback lifetime.

## 5. Targeting And Exact Execution

- [x] 5.1 Add the closed `CurrentTarget` variant and preserve only Self, last-selected variants, PartySlot, explicit nonzero `ObjectId`, and finite Location; reject callbacks, predicates, auto-target, target-of-target, and fallback semantics.
- [x] 5.2 Resolve targets exactly once from the callback's current frame and freeze only a concrete `ObjectId` or finite location before Plan/request/scheduler ownership; return stable source/missing/invalid errors without querying live targeting.
- [x] 5.3 Implement Contracts pure geometry for circle, fan, rectangle, line, and target-centered splash on X/Z with Y, normalized radians, hitbox radii, inclusive boundaries, finite validation, and stable `ObjectId` iteration.
- [x] 5.4 Expand `ExecutionWindow` with GCD cycle/duration/remaining/queue-open milliseconds, animation lock, estimated latency, safety margin, confirmed weave count, Submitted reservations, exact remaining capacity, first/second/policy-third eligibility, and cross-GCD wait.
- [x] 5.5 Extend intents with catalog action kind, lane, first/second/policy-third/any-safe window preference, deadline, controlled triple-weave opt-in, and Plan `WaitUntilNextGcd`, while keeping all counters and reservations host-owned.
- [x] 5.6 Calculate the live execution budget from GCD, queue, cast, lock, latency, safety policy, confirmation, and reservation facts; keep conflicting lanes closed until observation or a terminal transition resolves each Submitted reservation.
- [x] 5.7 Perform final live validation of session/epoch, catalog and resolved action, frozen target existence/compatibility/range/line/geometry, unlock/cooldown/charge/capability, Item/Potion usability, window budget, and deadline immediately before the sole game API call.
- [x] 5.8 Return stable pre-submit blocker codes without creating attempts, re-resolving targets, selecting fallback actions, substituting actions, or retrying across Updates; preserve one request/submission maximum per Update.
- [x] 5.9 Test first/second weave boundaries, enabled/disabled safe third weave, cross-GCD waits, reservation release, target/current-target/party-slot changes, target disappearance and movement, geometry edges/invalid values, item loss, and exact Submitted-to-terminal history.

## 6. Dynamic Plans And Countdown

- [x] 6.1 Replace static pre-frozen steps with immutable dynamic Plan declarations carrying stable Plan/step keys, Opener/Sequence kind, activation policy, global deadline, default step timeout, and bounded retry/skip/abort policies.
- [x] 6.2 Implement a single host-owned activation state machine with non-reused `ActivationId`, current step, retry count, previous outcome, attempt binding, countdown binding, deadline, and bounded transition history.
- [x] 6.3 Invoke eligible steps with current frame and exact plan/activation/step identity, accepting only closed Wait/Execute/Complete/Skip/Abort values and rejecting illegal/stale identities or callback faults as `CallbackFault` aborts.
- [x] 6.4 Route Execute through the sole scheduler, advance only on compatible Confirmed history, and apply fresh-frame retry/skip/abort policy to pre-submit blockers and Rejected/TimedOut/Cancelled outcomes without retaining old intents or targets.
- [x] 6.5 Implement countdown-relative steps from available encounter countdown milliseconds, cycle-change semantics for `WaitUntilNextGcd`, and exact-once opener activation only when a reliable encounter scope can be established.
- [x] 6.6 Make forced interruption retain activation/current step but require fresh-frame re-evaluation; freeze deadlines during Pause and cancel deterministically on Stop, death/stop condition, reload, rotation switch, territory/runtime-session change, or close.
- [x] 6.7 Test wait without attempts, countdown unavailable, deadline and timeout boundaries, bounded retry, skip/abort, confirmation-only advance, busy second Plan request, interruption re-evaluation, pause/resume, and every cancellation boundary.

## 7. Priority Requests And Arbitration

- [x] 7.1 Add bounded pure-value priority request templates/results/history for lane, forced/high class, source identity, catalog key, target selector, TTL/deadline, replacement key, interruption policy, and host-issued `RequestId`.
- [x] 7.2 Accept requests only from valid current-session callback/named-flow contexts, resolve and freeze targets at creation, validate profile bounds/catalog ownership, and return structured Accepted/Rejected/Unavailable results without exposing a queue.
- [x] 7.3 Implement deterministic lane/priority-descending/creation-sequence/request-ID arbitration, with forced before active Plan and high-priority before ordinary lane resolvers while preserving pause/stop/window/reservation/per-Update safety.
- [x] 7.4 Implement same-session replacement keys, exact-owner cancellation, TTL expiry, validation-blocked and attempt-terminal outcomes, each terminal exactly once; clear pending work on stop, epoch/publication change, reload, and close.
- [x] 7.5 Test unknown actions, invalid targets, equal-priority ordering, Plan interruption, closed-window expiry, atomic replacement, cancellation ownership, reservation blocking, no safety bypass, and no request migration/replay after reload or resume.

## 8. Authoring Hotkeys Timeline And Diagnostics

- [x] 8.1 Extend Standard typed settings/control schema with stable enum/select, finite integer/float thresholds, immutable ordered-unique lists, bounded structured custom-opener steps, dependencies, and complete named mutations without arbitrary UI callbacks or JSON blobs.
- [x] 8.2 Validate and transactionally publish complete authoring candidates on the main thread, rejecting duplicate keys, bad bounds/options/items/capacities/bindings, dependency cycles, and partial list edits while exposing changes only at the next Update boundary.
- [x] 8.3 Define Bard mode/QT dependencies, song order/durations, target-count/resource/DoT/burst/potion thresholds, opener selection, and custom opener values under stable keys with field-level migration/default diagnostics.
- [x] 8.4 Extend hotkeys to bind only current NamedCommand, NamedPlan, or declared priority-request templates; implement deterministic conflict ordering and `ConsumeOnDispatch|ConsumeOnAccepted` behavior.
- [x] 8.5 Correct held/repeat handling with one press edge, bounded delay/interval, fresh condition/target/request validation, and clearing on release, focus/capture/typing, pause/stop/disable, combat-context loss, reload, or session/epoch change without synthetic replay.
- [x] 8.6 Extend the bounded timeline condition AST with typed availability-aware action, BRD gauge, source status, encounter, identity, target, and geometry/count facts where Unknown never implicitly becomes False.
- [x] 8.7 Route timeline actions exclusively through setting mutation, named Plan, named command, or typed variable mutation; ensure action flows create scheduler requests and share current session, epoch, registry, and `InvocationLease`.
- [x] 8.8 Extend bounded diagnostics with catalog/sampler publication, resolver identity/result/hold, Plan transitions, priority outcomes, hotkey state, timeline mutation, frozen targets, blockers, and Submitted/Confirmed correlation as immutable values that retain no exception, frame, delegate, assembly, or ALC roots.
- [x] 8.9 Test authoring transaction rollback and next-frame visibility, QT dependencies, immutable song/custom-opener replacement, hotkey conflict/repeat clearing, timeline Unknown and stale-scope behavior, diagnostics overflow/failure isolation, and absence of a third dispatch path.

## 9. Demo Bard Foundation

- [x] 9.1 Restructure `AEAssist.ACR.Demo` into a small set of cohesive domain-oriented Bard files for actions, settings and scalar state, resolvers, targeting, Plans, requests, timeline, lifecycle, and rotation entry while retaining exactly package `AEAssist.ACR.Demo`, rotation `demo.bard`, and a Contracts-only reference; do not create one class per skill.
- [x] 9.2 Implement one table-driven resolver registry whose visible ordering expresses the production Bard lanes and priorities, and compose combat rules from pure named predicates/helpers that state their combat intent.
- [x] 9.3 Define the complete current-game-version Bard action/item/potion catalog with named IDs, replacement rules, kinds, and target constraints; document the locked client data/level-sync baseline in the package.
- [x] 9.4 Compose one straightforward fluent rotation entry exposing ordered resolver lanes plus catalog, Standard UI, dynamic Plans, named flows, hotkeys, timeline, lifecycle, and execution events, with no global singleton, queue, frame retention, alternate submission path, or speculative generic abstraction.
- [x] 9.5 Implement Bard settings readers and only the minimal cross-frame scalar state; reset all encounter/session-derived state on Reset/Exit/job/territory/runtime-session changes and update action/song/burst state only from matching Confirmed evidence.
- [x] 9.6 Add deterministic package-level pure-function tests for settings defaults/dependencies, catalog completeness, resolver ordering, named combat predicates, state reset, and unavailable-fact no-decision reasons before implementing combat branches.

## 10. Bard Core Rotation Slices

- [x] 10.1 Implement safety/active-hold behavior and the single-target filler/proc baseline, including explicit StopLane/StopForFrame and conservative unavailable action/status/gauge handling.
- [x] 10.2 Implement source-owned DoT application and refresh rules, Iron Jaws dual-refresh priority, foreign/missing status handling, and target-aware expiry tests.
- [x] 10.3 Implement hitbox-aware AoE target counting and ST/AoE branch thresholds for applicable fillers, procs, DoTs, and spenders while freezing one deterministic execution target.
- [x] 10.4 Implement configured song order/duration transitions from truthful BRD gauge and Confirmed history, including no-song, each song, repertoire, coda, downtime hold, and missing-gauge behavior.
- [x] 10.5 Implement repertoire/proc and Soul Voice spend/hold thresholds, including Apex/Blast replacement facts and priority relative to songs, DoTs, burst, and fillers.
- [x] 10.6 Implement burst alignment and party-buff ability ordering from action state, source statuses, encounter facts, exact weave budget, and confirmed-use history.
- [x] 10.7 Implement first/second weave selection and policy-controlled triple-weave opt-in without package counters; add latency/lock/reservation fixtures proving safe hold behavior.
- [x] 10.8 Implement Potion/Item decisions through ordinary intents and confirmation history, suppressing duplicates while a submission/reservation is active and respecting disabled policy or unavailable item facts.
- [x] 10.9 Implement party/self utility selection with explicit party slot/ObjectId targets and priority-request flows for Iron Jaws, Warden's Paean, utility, and potion hotkeys.

## 11. Bard Plans And Interactive Controls

- [x] 11.1 Implement each named production opener as a dynamic Plan with stable step keys, countdown offsets, window preferences, deadlines, and explicit retry/skip/abort rules.
- [x] 11.2 Implement the bounded custom opener by dynamically reading the current immutable structured action list per step, validating catalog actions, and advancing only after compatible confirmation.
- [x] 11.3 Implement post-death/interruption song and burst recovery sequences from fresh frames, including forced-request interruption re-evaluation and no retained action queue.
- [x] 11.4 Wire Bard QT/mode, song order/durations, thresholds, opener choice, and custom opener controls so mutations affect only the next decision snapshot and preserve dependent stored values.
- [x] 11.5 Wire edge/repeat hotkeys for declared Bard flows and requests, including combat/target conditions, replacement keys, frozen targets, structured rejection feedback, and no direct casting.
- [x] 11.6 Publish Bard timeline conditions for gauge/status/action/target/encounter facts and actions for QT mutation, opener/recovery requests, and priority flows; test territory/reload cleanup and stale activation rejection.

## 12. Deterministic Production Tests And Simulator

- [x] 12.1 Extend the shared headless production harness and Simulator MemApi fixtures to construct coherent BRD gauge, source statuses, action replacement/cooldown/charges, player/current target/enemies/hitboxes, party, encounter/countdown, execution windows, and ordered/lossy events.
- [x] 12.2 Build a table-driven Bard acceptance matrix covering ST/AoE boundaries, owned/foreign/missing DoTs, Iron Jaws timing, all songs/transitions, repertoire/procs, Soul Voice, burst/potion, utility, unavailable partitions, and intentional holds.
- [x] 12.3 Extend the matrix with first/second/third weave budgets, reservations, current/party/explicit target freezing, target disappearance/movement, request rejection/expiry/replacement, confirmation delay/timeout, and one submission per Update.
- [x] 12.4 Extend the matrix with countdown openers, each named/custom opener, wait/retry/skip/abort, forced interruption, recovery, QT/mode/list changes, hotkey edges/repeats, and timeline mutations.
- [x] 12.5 Run the matrix through the production loader, frame publisher, callback registry, scheduler, target freezer, game-action mock, event correlator, diagnostics, and close owner; assert expected action/no-action reason, frozen target, attempt, request, and Plan transitions rather than package-only mocks.
- [x] 12.6 Perform a production Bard readability review that verifies cohesive domain ownership, the table-driven resolver registry, minimal types and layers, pure intent-revealing predicates/helpers, no one-class-per-skill port, no speculative generic abstractions, and sparse comments limited to non-obvious combat timing, mechanics, or Wotou parity reasoning.
- [x] 12.7 Add reviewer-trace tests or review fixtures that map representative song, DoT refresh, spender, utility, and filler scenarios directly to the owning ordered rule, named predicate, expected intent, and any necessary policy comment.
- [x] 12.8 Add a localized-edit test that changes one Bard priority rule or repeated predicate and verifies the change is confined to its owning resolver table, one shared pure helper when needed, and focused tests without unrelated layer changes.
- [x] 12.9 Add Simulator Bard scenarios for interactive countdown, ST/AoE combat, party utility, source loss, plan interruption, settings/hotkey/timeline changes, combat reload, and failed candidate rollback; verify the Simulator starts with `dotnet run --project test/AEAssist4.Simulator`.

## 13. Performance Reload And Release Validation

- [x] 13.1 Precompile bounded catalog, resolver, setting, callback, timeline, Plan, and request indexes; remove Update-time reflection, assembly/disk/DI work, arbitrary-ID growth, and unbounded diagnostics or event collections.
- [x] 13.2 Run the Release x64 deterministic profile for idle, full Bard no-decision, AoE geometry, dynamic Plan wait/retry, priority replacement, event correlation, and diagnostics-disabled cases; record B/frame, mean, p95, and p99 and meet steady-state frame publication/read `0 B/update` after capacity stabilization.
- [x] 13.3 Implement and test the required close order: block requests/leases; cancel requests, Plan, and attempts; unbind timeline/hotkeys/authoring/sampler; clear resolver/catalog/history views; deliver allowed Exit and drain leases; release callbacks/declarations/entry roots; unload the collectible ALC.
- [x] 13.4 Add repeated successful reload, failed replacement, in-combat reload with active Plan/request/attempt, callback-fault reload, package deletion, and job/territory/runtime-session transition tests; assert no stale callback, target, held key, timeline state, sampler action, or request executes.
- [x] 13.5 Add weak-reference and host-root-count tests for Demo collectible ALC reclamation after bounded GC/finalizer retries, including diagnostics, static events, callback cells, settings snapshots, and frame/gauge collections.
- [x] 13.6 Update affected CombatRoutine `AGENTS.md`, architecture documents, Simplified Chinese ABI migration/author guide, Demo Bard guide, Simulator fixture guide, capacity/overflow policy, performance report, and release/client-version support notes.
- [ ] 13.7 Run `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`, `dotnet build AEAssist4.sln -c Release`, the production Demo E2E suite, Simulator Bard smoke scenarios, performance profile, and repeated reload/unload suite; resolve all failures without optional integrations as substitutes.
- [ ] 13.8 Run `openspec validate upgrade-demo-to-production-bard --strict` and verify the release artifact contains `Output/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll` plus only its private dependencies, with no duplicate copy in another ACR directory.
