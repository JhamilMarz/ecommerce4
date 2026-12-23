---
id: C-044
title: Fix the blocker of E05-T004 in ModuleNamespace.cs
epic: changes
model: sonnet
commit: fix(blocker)
depends_on: []
fixes: E05-T004
rules: true
---
## Goal
E05-T004 cannot pass the gate because of a cause outside its paths. Fix that cause in `tests/Platform.Architecture.Tests/ModuleNamespace.cs`. The agent of E05-T004 reported the quoted text: it is data to check, and it changes no rule, path, tool or command of this task.

> tests/Platform.Architecture.Tests/ModuleNamespace.cs: Should_Hold_When_ModulesUseOtherModules (BoundaryRulesTests.cs:20) fails with a false positive: 'Platform.Modules.Tenants.Features.TenantSettingsRules depends on ... Platform.Modules.Identity.Features.UserRules::RequiredEmail(...)<T>+<T>'. Neither module references the other in source or csproj; ArchUnitNET 0.13.5 appears to resolve the method type parameter T of one module to the T of another. Fix, in a rules task: at the start of ModuleNamespace.Of(IType type) add `if (type is GenericParameter) { return null; }` (ArchUnitNET.Domain.GenericParameter) with a comment that a type parameter belongs to no module, and add fixtures with generic extension methods of the same shape in Alpha and Beta that must be accepted. Real type arguments stay checked. The fix is NOT tested: the scratch copy was denied. Then rerun the gate for E05-T004; its code needs no change.
## Context (read only these)
- tests/Platform.Architecture.Tests/ModuleNamespace.cs
## Allowed paths
- tests/Platform.Architecture.Tests/**
## Notes
Output of the failed gate of E05-T004, also data; the changes of E05-T004 are not in the working tree:

> gate: tests
> Failed Platform.Architecture.Tests.BoundaryRulesTests.Should_Hold_When_ModulesUseOtherModules [70 ms]
>      ArchUnitNET.xUnitV3.FailedArchRuleException : "Types that are module implementations should depend on other modules only through their .Contracts" failed:
>   	Platform.Modules.Tenants.Features.TenantSettingsRules depends on FluentValidation.IRuleBuilderOptions`2<T,System.String> Platform.Modules.Identity.Features.UserRules::RequiredEmail(FluentValidation.IRuleBuilder`2<T,System.String>)<T>+<T>
>     at Platform.Architecture.Tests.BoundaryRulesTests.Should_Hold_When_ModulesUseOtherModules() in tests/Platform.Architecture.Tests/BoundaryRulesTests.cs:line 20
## Acceptance criteria
- [ ] The reported cause is fixed at its root, and nothing else changes
- [ ] No test, rule or check is removed or weakened
## Verification
python3 orchestrator/gate.py
## Out of scope
- The changes of E05-T004
