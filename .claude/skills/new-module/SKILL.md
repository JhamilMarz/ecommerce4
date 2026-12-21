---
name: new-module
description: Create an empty platform module with its project, Contracts project, CLAUDE.md, schema and test project. Use when a task adds a new module under src/Modules; not for adding a feature to an existing module.
---

# New module

Read first: [architecture.md](../../../docs/architecture.md) ("Repository layout", "Module anatomy") and [conventions.md](../../../docs/conventions.md) ("Naming"). `<M>` is the module name in PascalCase.

If a module already exists, copy its project files and registration. If a step needs a building block that does not exist yet, skip that step and report it; do not invent the API.

1. Check that the task's `Allowed paths` cover `src/Modules/<M>/**`, `tests/Platform.Modules.<M>.Tests/**`, `Platform.slnx` and, if the module is registered now, `src/Host/Platform.Host/**`. If not, stop and report it.
2. Create `src/Modules/<M>/Platform.Modules.<M>.Contracts/Platform.Modules.<M>.Contracts.csproj`. It holds only public DTOs and integration events, and never references a module implementation.
3. Create `src/Modules/<M>/Platform.Modules.<M>/Platform.Modules.<M>.csproj`, with references to its own `.Contracts` and the building blocks it uses. Reference other modules only through their `.Contracts`.
    - Shared properties come from `Directory.Build.props`, package versions from `Directory.Packages.props`. Do not repeat them.
    - Add `<InternalsVisibleTo Include="Platform.Modules.<M>.Tests" />` in an `ItemGroup`, so tests can reach internal types.
    - Add `<InternalsVisibleTo Include="Platform.Host" />` too: the code `Mediator` generates in the host names the internal handlers ([ADR-0004](../../../docs/adr/0004-cqrs-mediator-result.md)).
4. Add `<M>Module.cs` at the project root, in namespace `Platform.Modules.<M>`. It implements `IModule` (`Platform.Web.Modules`) and is the module's only public type; its responsibilities are in "Module anatomy". Create the other folders only when they get a file.
5. Schema: the module owns one schema in the platform database, named after the module in snake_case. Set it as the default schema of the module's DbContext. Create the first migration with the `add-migration` skill once there is an entity.
6. Write `src/Modules/<M>/Platform.Modules.<M>/CLAUDE.md`, at most 40 lines. Link to docs; do not copy rules from them. Include:
    - purpose and boundaries: what the module owns and what it does not
    - schema name, and the Contracts and events it publishes or consumes
    - golden slice: path of the feature folder to copy, or "none yet"
    - test command of the module
7. Create `tests/Platform.Modules.<M>.Tests/Platform.Modules.<M>.Tests.csproj` with a reference to the module project. Test packages and settings come from `tests/Directory.Build.props`. Add at least one real test.
8. Add the three projects to `Platform.slnx`: the two module projects in folder `/src/Modules/<M>/`, the test project in `/tests/`.
9. If the task asks to register the module: reference its project from `src/Host/Platform.Host` and add `new <M>Module()` to the `IModule[] modules` list in `Program.cs`, which is passed to `AddModules`.
10. Do not register the module in the architecture tests. `Platform.Architecture.Tests.csproj` finds it through the glob `../../src/**/*.csproj`, and the rules select types by namespace.
11. Verify:
    ```
    dotnet test tests/Platform.Architecture.Tests
    python3 orchestrator/gate.py
    ```
