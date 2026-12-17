---
name: new-slice
description: Add a feature (command or query with its endpoint and tests) to an existing module by copying the module's golden slice. Use when a task adds an endpoint or use case under Features/.
---
# New slice

Rules: [conventions.md](../../../docs/conventions.md) ("Naming", "Vertical slice anatomy", "CQRS and results", "Testing") and [errors.md](../../../docs/errors.md).

1. Read the module's `CLAUDE.md` and find the golden slice it names.
2. **If it names none, or the folder does not exist, stop and report it.** Do not design a slice structure, and do not copy from another module unless the task says so.
3. Read every file of the golden slice and its tests.
4. Copy the folder to `Features/<VerbNoun>/` and rename files, types and namespace. Keep the structure, the order of the code and the visibility.
5. Replace the behavior with that of the task: request and response, validation, handler, route, permission and HTTP mapping. Remove what the new feature does not need.
6. Add new error codes to the module's `Domain/<Module>Errors.cs`. Reuse an existing code when it has the same meaning.
7. Add the endpoint mapping, permission and menu item where the golden slice has its own, if that is not automatic.
8. If the entity model changes, use the `add-migration` skill.
9. Copy the golden slice's tests and adapt them. "Testing" in the conventions lists which tests every slice needs.
10. Search the new files for leftover names of the golden slice.
11. Run the task's `Verification` command, then:
    ```
    python3 orchestrator/gate.py
    ```

If the task cannot follow the golden slice, make the smallest deviation and explain it in the result.
