## MODIFIED Requirements

### Requirement: Rotation capabilities use fluent opt-in composition
Contracts SHALL provide a sealed fluent `Rotation` whose creation is parameterless and returns a builder; resolvers, UI, static or dynamic Plans, Plan bindings, commands, timeline, lifecycle, events, and disposal SHALL be optional chain operations; adding a future optional operation SHALL NOT require existing ACR state classes to implement a new interface member. Resolvers SHALL be registered via `Rotation.Resolver(ResolverLane lane, ResolverCallback handler, ResolverExceptionPolicy policy = Continue)` without a manual string key; the declaration order within a lane IS the call order (no explicit numeric priority). The API SHALL NOT accept a resolver key parameter, a separate declaration list, a single string-switch callback, or a numeric priority field. The host SHALL auto-derive a diagnostic name for each resolver from the handler delegate's `Method.Name` when it is a named method (e.g. `"GcdBurst"`), falling back to `"{lane}#{ordinal}"` (e.g. `"Gcd#3"`) for lambdas. Commands SHALL be registered via `Rotation.Command(NamedCommandCallback handler)` without a manual name parameter; the host SHALL auto-derive the diagnostic name the same way. Each `PlanDefinition` SHALL carry its own `PlanStepCallback`. The API SHALL be composable enough for one Bard rotation to declare ST/AoE, DoT, songs, gauge spenders, burst, potion, utility, openers, recovery, QT, hotkeys, and timeline behavior without obtaining host services, an alternate submission callback, or a per-capability string-switch dispatcher.

#### Scenario: Minimal rotation
- **WHEN** a package returns `Rotation.Create().Resolver(ResolverLane.Gcd, filler)` without optional chaining
- **THEN** the host loads only that resolver with an auto-derived diagnostic name and does not register optional callbacks

#### Scenario: Resolver diagnostic name derived from method
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, GcdBurst)`
- **THEN** the host derives diagnostic name `"GcdBurst"` from the handler's `Method.Name` and uses it in logs and `InvocationIdentity`

#### Scenario: Lambda resolver gets ordinal fallback name
- **WHEN** a resolver is registered as `rotation.Resolver(ResolverLane.Gcd, (_, _) => ResolverResult.NoDecision)`
- **THEN** the host derives diagnostic name `"Gcd#0"` (or the next ordinal for that lane) since the lambda's compiler-generated name is not human-readable

### Requirement: Fluent declarations freeze once
The host SHALL deep-copy, freeze, and validate a returned `Rotation` during candidate preparation. Freezing SHALL recursively copy catalogs, resolver declarations (auto-derived key, lane, exception policy, and bound handler, preserving declaration order), Plan/step declarations, control options, ordered song/custom-opener lists, hotkeys, timeline ASTs, and every nested collection into Contracts-owned immutable values. Freezing SHALL reject the complete candidate when: any resolver lacks a non-null handler; mutation after freeze occurs; a single-capability is published twice; the same handler delegate is registered twice in the same lane; an invalid cross-reference is found (binding→plan, hotkey→binding/command/priority-request-template, timeline action→binding/mutation/variable); a package-owned mutable collection is retained; or callback/declaration mismatch occurs.

#### Scenario: Duplicate capability
- **WHEN** a package chains the same single capability twice
- **THEN** candidate preparation fails before snapshot replacement

#### Scenario: Same handler registered twice in same lane
- **WHEN** a package calls `rotation.Resolver(ResolverLane.Gcd, GcdBurst)` twice with the same handler
- **THEN** freeze throws `InvalidOperationException` and the candidate rolls back

#### Scenario: Author mutates a source list after return
- **WHEN** the package changes its song-order or custom-opener list after returning the Rotation
- **THEN** the frozen candidate remains unchanged and exposes no reference to the package list
