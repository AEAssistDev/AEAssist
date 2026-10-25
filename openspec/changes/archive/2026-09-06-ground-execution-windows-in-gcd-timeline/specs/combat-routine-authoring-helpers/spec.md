## MODIFIED Requirements

### Requirement: Weave preference selection uses host helper
Contracts SHALL provide `ExecutionWindowExtensions.PreferWeave(in CombatFrame)` returning the `WindowPreference` derived purely from `frame.ExecutionWindow`: `AnySafe` when `CanSubmitOgcd` is true, `PolicyThirdWeave` when `PolicyThirdWeaveEligible` is true, otherwise `AnySafe`. The helper SHALL NOT return ordinal preferences（`FirstWeave`/`SecondWeave` 已删除）. `LateWeave`（后半窗口）SHALL be declared explicitly by the author per action semantics（爆发类 buff）and SHALL NOT be derived by `PreferWeave`. The helper SHALL be deterministic and stateless, and SHALL NOT consult host settings beyond the frame. The Demo reference rotation SHALL use it in place of any private `Window()` helper. This helper SHALL reside in a file named `WeaveExt.cs`.

#### Scenario: 安全窗口开放时的默认推导
- **WHEN** a resolver calls `PreferWeave` while `CanSubmitOgcd` is true and policy-third is not eligible
- **THEN** `PreferWeave` returns `AnySafe` without the author re-deriving the switch

#### Scenario: 作者声明爆发窗意图
- **WHEN** the Demo burst resolver wants Raging Strikes in the second-half window
- **THEN** it constructs the intent with `WindowPreference.LateWeave` explicitly instead of relying on `PreferWeave`
