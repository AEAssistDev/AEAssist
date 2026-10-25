## 1. Contracts ABI

- [x] 1.1 Rename package, rotation catalog, UI, setting and binding author-facing types to the selected concise vocabulary
- [x] 1.2 Implement sealed fluent `Rotation`, required resolver creation, optional capability chaining and one-time freeze validation
- [x] 1.3 Increment Contracts ABI major version and add Chinese XML documentation for public lifecycle and snapshot semantics
- [x] 1.4 Add ABI shape tests proving the removed wide interface and absence of Core/UI renderer dependencies

## 2. Host Integration

- [x] 2.1 Adapt candidate loading to freeze fluent rotations and validate package callback target ALCs
- [x] 2.2 Register only opted-in callbacks and store required/optional callback IDs without per-frame capability discovery
- [x] 2.3 Clear fluent, frozen and registry delegate roots in revoke/drain/dispose/unload order
- [x] 2.4 Rename Core rotation UI/session/runtime/binding types where they directly mirror the simplified author API

## 3. Package And Tests

- [x] 3.1 Convert ACR.Demo to an ordinary Bard state object composed through fluent `Rotation`
- [x] 3.2 Update focused unit tests for UI/settings, callback defaults, validation and resolver-only registrations
- [x] 3.3 Update production E2E and ALC replacement/delete/failure collection tests for fluent delegate ownership
- [x] 3.4 Update benchmark fixtures and verify the callback hot path adds no capability scan or avoidable allocation

## 4. Documentation And Verification

- [x] 4.1 Update the Chinese package author guide, production specification and affected AGENTS.md files with the fluent API and new vocabulary
- [x] 4.2 Self-review all public class names and remove remaining misleading author-facing `Authoring*` or oversized package interface names
- [x] 4.3 Run Contracts, Demo, Core and solution Release builds plus CombatRoutine tests
- [x] 4.4 Run strict OpenSpec validation and confirm all implementation tasks and specs match
