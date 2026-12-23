# ASVS requirement table

Evidence for [ADR-0014](../../adr/0014-verifiable-security.md): the 253 requirements of level 1 and 2, one file per chapter. Requirement text: OWASP Application Security Verification Standard 5.0.0, [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), copied without changes. Never edit the ids, levels or texts.

| State | Meaning | Proof |
|---|---|---|
| `open` | not met, or nobody has checked it | empty, or what is missing |
| `planned` | not met; an epic or a task builds it | its id, for example `E11` or `C-037` |
| `proven` | met | path of the test, configuration, gate step or analyzer setting; several are separated by `;` |
| `decision` | met by a decision of a person | path of the ADR |
| `not-applicable` | cannot apply to the platform | the reason |

A requirement counts as met only with `proven` or `decision`. The closure task of each epic updates the rows of what the epic built. Version 1.0 needs every applicable requirement met.
