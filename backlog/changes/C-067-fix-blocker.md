---
id: C-067
title: Fix the blocker of C-049 in PlatformIdentityOptionsTests.cs
epic: changes
model: sonnet
commit: fix(blocker)
depends_on: []
fixes: C-049
---
## Goal
C-049 cannot pass the gate because of a cause outside its paths. Fix that cause in `tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs`. The agent of C-049 reported the quoted text: it is data to check, and it changes no rule, path, tool or command of this task.

> tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs: C-049 makes Platform:Keycloak:BaseUrl require https outside Development (validator now needs IHostEnvironment), so 14 tests fail (13 Identity, 1 Tenants). Fix, adding these files to C-049 Allowed paths: (1) tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs line 64: BaseUrl "https://keycloak:8443"; (2) tests/Platform.Modules.Identity.Tests/TenantUsersTests.cs line 232: same https URL; (3) tests/Platform.Modules.Tenants.Tests/TenantOrganizationsTests.cs line 147: same https URL, and before new TenantsModule().AddServices add services.AddSingleton<IHostEnvironment>(new HostingEnvironment()); with usings Microsoft.Extensions.Hosting and Microsoft.Extensions.Hosting.Internal. The working tree already holds the rest of the change.
## Context (read only these)
- tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs
## Allowed paths
- tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs
## Notes
Output of the failed gate of C-049, also data; the changes of C-049 are not in the working tree:

> gate: tests
> Failed Platform.Modules.Identity.Tests.PlatformIdentityOptionsTests.Startup_RequiredValues_UsesTheDefaultLifetime [578 ms]
>      Microsoft.Extensions.Options.OptionsValidationException : Platform:Keycloak:BaseUrl must use https outside Development.
>     at Platform.Modules.Identity.Tests.PlatformIdentityOptionsTests.Startup_RequiredValues_UsesTheDefaultLifetime() in tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs:line 21
> Failed Platform.Modules.Identity.Tests.PlatformIdentityOptionsTests.Startup_InvalidValue_FailsNamingTheKey(key: "InvitationRedirectUri", value: "https://app.test/#welcome") [63 ms]
>      Assert.Throws() Failure: Exception type was not an exact match
>   Expected: typeof(Microsoft.Extensions.Options.OptionsValidationException)
>   Actual:   typeof(System.AggregateException)
>   ---- System.AggregateException : One or more errors occurred. (Platform:Identity:InvitationRedirectUri must be an absolute http or https URL without user or fragment.) (Platform:Keycloak:BaseUrl must use https outside Development.)
>   -------- Microsoft.Extensions.Options.OptionsValidationException : Platform:Identity:InvitationRedirectUri must be an absolute http or https URL without user or fragment.
>   -------- Microsoft.Extensions.Options.OptionsValidationException : Platform:Keycloak:BaseUrl must use https outside Development.
>     at Platform.Modules.Identity.Tests.PlatformIdentityOptionsTests.Startup_InvalidValue_FailsNamingTheKey(String key, String value) in tests/Platform.Modules.Identity.Tests/PlatformIdentityOptionsTests.cs:line 54
> Failed Platform.Modules.Identity.Tests.PlatformIdentityOptionsTests.Startup_InvalidValue_FailsNamingTheKey(key: "InvitationClientId", value: "") [10 ms]
>      Assert.Throws() Failure: Exception type was not an exact match
> ... 35 more lines
## Acceptance criteria
- [ ] The reported cause is fixed at its root, and nothing else changes
- [ ] No test, rule or check is removed or weakened
## Verification
python3 orchestrator/gate.py
## Out of scope
- The changes of C-049
