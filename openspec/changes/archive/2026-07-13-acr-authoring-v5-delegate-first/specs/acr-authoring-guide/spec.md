# acr-authoring-guide Delta Specification

## ADDED Requirements

### Requirement: Author guide is an offline self-contained HTML page
The repository SHALL provide `docs/acr-guide.html` as a single self-contained HTML file that renders correctly when opened directly from the filesystem without any network access. The file SHALL inline the Mermaid renderer (`mermaid.min.js`) so all diagrams render offline; it SHALL NOT depend on any CDN or external stylesheet. The file SHALL be written in Simplified Chinese and use a readable serif/sans-serif system font stack.

#### Scenario: Author opens the guide offline
- **WHEN** a developer opens `docs/acr-guide.html` by double-clicking with no network connection
- **THEN** every Mermaid diagram renders as a diagram (not as source text) and all sections are readable

### Requirement: Author guide covers the four core diagram groups
`docs/acr-guide.html` SHALL include exactly four Mermaid diagram groups: (1) per-frame timing and callback pipeline showing `IFramework.Update → Coordinator → CombatScheduler` decision order (observe → correlate → expire → window → plan → priority → resolver → submit → deliver); (2) the full Plan state machine (`Active → Wait → ExecuteSelected → AttemptBound → Confirmed/Retry/Skipped/Interrupted/Completed/Aborted/Cancelled`); (3) Settings/Hotkey/Timeline data flow (`RotationUi` declaration → `AtomicJsonStore` persistence → `PublishFrame` → `CallbackContext.Settings` cycle, plus hotkey priority evaluation and timeline trigger→mutation flow); (4) target-freeze and execution-event loop (`ActionIntent → ActionTargetResolver.Resolve → IMemApiAction.TryUseAction → CombatEvent → Correlate → ExecutionEvent`). Each diagram SHALL be accompanied by a short Simplified-Chinese prose explanation.

#### Scenario: Reader follows the execution loop
- **WHEN** a reader opens the target-freeze and execution-event section
- **THEN** a Mermaid sequence diagram shows the full intent→freeze→request→event→correlate→deliver loop before the prose explanation

### Requirement: Author guide examples use the v5 delegate-first API
Every code example in `docs/acr-guide.html` SHALL use the v5 `Rotation.Create()` delegate-first builder API with per-declaration handlers (`.Resolver(key, lane, handler)` in declaration order with no numeric priority, `.Command(name, handler)`, per-plan `PlanStepCallback`). The guide SHALL NOT contain any resolver/command string-switch example. A "from zero to a runnable ACR" walkthrough SHALL cover package entry, action catalog, resolver, settings, plan, hotkey, timeline, and lifecycle in chapter order.

#### Scenario: Author copies a resolver example
- **WHEN** an author copies the resolver example from the guide
- **THEN** the pasted code uses `.Resolver("gcd.dots", ResolverLane.Gcd, 100, (frame, ctx) => ...)` and contains no `context.Invocation.Key` string switch
