## ADDED Requirements

### Requirement: Loader consumes frozen fluent rotations
The loader SHALL accept only the Contracts-owned fluent `Rotation`, validate non-static callback targets against the candidate ALC, and register only callbacks present in its frozen view. Session close SHALL revoke and drain callbacks, deliver optional Exit, remove callback cells, clear all delegate roots, run cleanup, and unload the candidate ALC.

#### Scenario: Resolver-only callback registration
- **WHEN** a candidate publishes only its required resolver
- **THEN** the registry contains no Plan, command, lifecycle or event callback for that rotation

#### Scenario: Fluent package unload
- **WHEN** a composed rotation is replaced or deleted
- **THEN** all fluent and frozen delegate roots are cleared and its collectible ALC can be reclaimed
