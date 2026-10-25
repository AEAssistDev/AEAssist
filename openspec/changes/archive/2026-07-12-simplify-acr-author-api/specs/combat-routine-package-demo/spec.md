## ADDED Requirements

### Requirement: Demo demonstrates fluent composition
Demo SHALL use one ordinary package-owned Bard state object and return a Contracts `Rotation` composed from required resolver plus optional UI, static Plan, Plan binding, command and execution-event capabilities. The state object SHALL NOT implement a host capability interface.

#### Scenario: Demo source is extensible
- **WHEN** an author inspects the Demo rotation entry
- **THEN** each optional capability is visible as one fluent chain operation and absent capabilities require no methods
