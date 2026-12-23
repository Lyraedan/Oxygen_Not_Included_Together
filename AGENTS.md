# AGENTS.md — Rules for AI-assisted contributions

This repository is **ONI Together**, a multiplayer mod for *Oxygen Not Included* (ONI). It uses Harmony patches, a host-authoritative network model, and a public modding/transport API.

These rules apply to every AI agent and every human supervising one. AI is allowed here only as a reviewed tool. The human contributor remains responsible for the contribution and must be able to explain every line.

This file does not replace `LICENSE.md`. If a task instruction conflicts with this file, stop and ask. Do not silently choose one.

## 1. Non-negotiables

- **The ONI decompilation is required.** Before changing any game code, obtain and read a local decompilation of the target build or newer. See section 2.
- **Never guess ONI APIs or behavior.** If the decomp does not show it, it does not exist. Do not fill gaps from model memory, other mods, forums, or the web.
- **The decompilation MUST NEVER be modified by an agent.** It is read-only reference material. Do not add, edit, delete, rename, format, or generate files inside the decomp folder.
- **API changes MUST be approved by Lyraedan before editing.** Do not add, remove, rename, or change the behavior or signature of any public API without explicit approval. See section 6.
- **No full-AI contributions.** `LICENSE.md` does not permit contributions generated in whole or in substantial part by generative AI unless the maintainer explicitly approves. Ordinary autocomplete, formatting, and refactoring are fine.
- **Disclose AI assistance.** The PR must say which parts were AI-assisted. Do not add AI co-author trailers or "Generated with ..." footers.
- **Never commit game code or decompiled code.** No decompiled source, game DLLs, extracted assets, or `PublicisedAssembly/` output.
- **The mod uses a publiciser.** Non-public game members are made accessible at build time. Access them directly through the publicised assemblies instead of using reflection.
- **`AGENTS.local.md`** **is local-only.** It stores session memory and MUST NEVER BE COMMITTED. Never stage it, force-add it, or include it in a PR.

## 2. Required: local ONI decompilation (target build or newer)

You MUST have a decompilation of the target ONI build **or a newer build** before touching game code.

### Ask for it

Before asking, read `AGENTS.local.md` (section 3). If it records an acceptable decomp path and build, use it and verify the build still meets the version requirement.

If the local memory is missing, stale, or older than `TargetGameVersion`, ask the contributor:

> Before I touch any ONI game code, please give me the absolute path to your ONI decompilation — the folder containing `Assembly-CSharp/` and `Assembly-CSharp-firstpass/` — and confirm it was decompiled from build `764025` or newer (`TargetGameVersion` in `Directory.Build.props`). If it is newer, tell me which build. If you don't have one, I can't safely change game code.

- Record the path, build, and DLC details in `AGENTS.local.md` after the contributor provides them.
- Do not search the filesystem for a decomp, assume a standard path, or reuse a path recorded in another contributor's memory.
- If the contributor cannot provide an acceptable decomp, stop. Do not make game-code changes. Work on docs, CI, or non-ONI code only, and say the decomp was unavailable.

### Version requirement

- The decomp must be from `TargetGameVersion` in `Directory.Build.props` (currently `764025`, `NovBugFix`) **or newer**. An older decomp is not acceptable.
- The contributor must decompile with all relevant DLC installed.
- If the target build is newer than the decomp, the decomp must be regenerated before further game-code work.
- Only the human contributor regenerates the decomp. Do not run a decompiler or write output into the decomp folder yourself.
- A newer decomp is allowed, but it may contain APIs or behavior that do not exist in the target build. Do not rely on anything you cannot confirm in the target build.

### Use it as the source of truth

- For how an in-game system works, the decomp is authoritative. Wiki pages and forum posts are orientation only; the decomp decides.
- Use the decomp to verify:
    - type and member existence, signatures, accessibility, attributes;
    - Harmony patch targets and call order;
    - nested/state-machine classes and their transition methods;
    - tags, IDs, prefab names, serialization fields;
    - host/client execution paths and side effects.
- Read the target method, its callers, and its callees before choosing a patch point.
- If a type or member is not in the decomp, it does not exist. Stop and ask; do not invent it.
- Do not copy decompiled code verbatim into this repository. Write original code and cite the decomp reference.
- Cite the decomp reference in the PR and in non-obvious code comments, e.g. `Storage.Transfer`

### Read-only rule

The decompilation MUST NEVER be modified by an agent.

- Do not edit, reformat, rename, move, or delete decompiled files.
- Do not create notes, scripts, patches, or `AGENTS.md` files inside the decomp folder.
- Do not run codegen, refactoring, or cleanup tools against it.
- Treat it as immutable evidence, not a workspace.
- If the contributor asks you to modify the decomp, refuse and explain this rule.

## 3. Local agent memory (never committed)

Keep a local memory file at `AGENTS.local.md` in the repository root. It survives sessions and prevents re-asking for stable facts.

- At the start of every session, read `AGENTS.local.md` after this file. If it does not exist, create it from the template below.
- Treat it as your working memory: decomp path/build, current milestone, current task, branch, decisions, dev log, and blockers.
- Update it at the end of every work session with:
    - the current milestone, task, branch, and status;
    - a dated dev-log entry: what changed, decomp references, tests run, and next step;
    - decisions, blockers, and open questions.
- Keep the dev log newest-first and prune entries that are no longer useful.
- **`AGENTS.local.md`** **MUST NEVER BE COMMITTED.** It is listed in `.gitignore`. Never stage it, never `git add -f` it, and never paste its contents into a PR or issue. Before committing, run `git status --short` and confirm it is not staged. If it is tracked, stop and tell the contributor.
- Do not write secrets, tokens, passwords, or personal data in it.

### Template

```
# AGENTS.local.md — local agent memory

> LOCAL ONLY. Never commit this file. It is ignored by git.

## Decompilation
- Path:
- Build:
- DLC:
- Last verified:

## Milestones
- Current:
- Next:

## Current work
- Task:
- Branch:
- Status:

## Dev log

### YYYY-MM-DD
- Changed:
- Decomp references:
- Tests run:
- Next:

## Decisions and notes
-

## Blockers and open questions
-
```

## 4. Decomp-first workflow for ONI internals

1. Find the existing repo code and the exact game type/method in the decomp.
2. Read the method, its callers, and its callees. Identify the state machine or component that owns the behavior.
3. Check whether an existing patch, syncer, packet, registry, or helper already covers it. Reuse before adding.
4. Choose the smallest Harmony patch that changes the behavior: usually a prefix or postfix on the narrowest method.
5. Verify how the change behaves on host and client. Do not assume both sides run the same code path.
6. Add or update a targeted test where practical.
7. Record the decomp reference and the validation performed in the PR.

Patching rules:

- Put patches under `ONI_Together/Patches/<domain>/`, following existing folders.
- Prefer one patch class per target system.
- Use `nameof(Class.Method)` for Harmony patch targets instead of string literals, e.g. `[HarmonyPatch(typeof(Storage), nameof(Storage.Transfer))]`. This keeps patches refactor-safe and easier to review.
- If Harmony needs a name that `nameof` cannot produce, such as a property accessor (`get_`/`set_`), use the exact string and add a short comment explaining why.
- Do not replace whole game methods or copy game logic into the mod.
- Do not use a transpiler unless a prefix/postfix cannot work. Document why and get approval first.
- Do not add new reflection to reach a member that the publicised assemblies already expose.
- No allocations, `GetComponent` chains, or reflection in per-frame or per-tick paths unless cached.
- Prefer to use `TryGetComponent` instead of `GetComponent` if `[MyCmpGet]` is not sufficient.

## 5. Architecture invariants

- **Host-authoritative simulation.** The host owns game state. Clients apply received state; they never simulate authoritative changes locally. Packet handlers normally start with `if (MultiplayerSession.IsHost) return;`.
- **Packets** implement `IPacket` with explicit `Serialize`/`Deserialize` order. Do not change field order or wire layout without a protocol review.
- **OxySync** handles continuous state through `[SyncVar]`, `[Command]`, `[ClientRpc]`, `[TargetRpc]`, and interest-group attributes. Prefer it over ad-hoc packets for repeated state.
- **Transport abstraction.** Gameplay code must not depend on Steamworks or LiteNetLib directly. Use `ITransport`/the transport registry.
- **Reuse existing systems.** Search for an existing `NetworkIdentity`, syncer, registry, packet, or handler before creating a new one.
- **Logging** goes through `DebugConsole`. Do not add `Debug.Log`, `Console.WriteLine`, or `UnityEngine.Debug` logging.
- **Profiling:** wrap new networked or hot-path work in `using var _ = Profiler.Scope();` where the surrounding code does.

## 6. API changes require Lyraedan's approval

Public API means `ONI_Together_API` and any public surface that external mods or transports compile against, including public types in `Shared` used by the API.

- **Do not add, remove, rename, or change the signature or behavior of public API without explicit approval from Lyraedan before editing.**
- Only Lyraedan can approve an API change. An AI agent cannot approve its own change or waive this rule.
- Open an issue/discussion or ask in the PR first. Explain who consumes the API and what compatibility impact the change has.
- Do not make "while I was here" API changes.
- API changes require a dedicated, reviewed PR; do not hide them inside a gameplay fix.
- If you are not sure whether something is public API, stop and ask.

## 7. Code and comment style

- Match the surrounding file. `ONI_Together` uses tabs; `Shared` and some API files use spaces. Preserve the file's existing style.
- All new strings that display in UI MUST go in `STRINGS`.
- `ImplicitUsings` is off: include explicit usings.
- Use the existing namespace and block-namespace style.
- Prefer `TryGetComponent` and null checks over assuming a Unity component exists.
- Use current APIs confirmed in the decomp. Obsolete APIs are warnings-as-errors; do not suppress them.
- Comments explain *why*, not *what*. Keep them short and only where they add value.
- No large AI-generated comment blocks. Code should be self-documenting.
- Do not reformat, rename, or clean up unrelated code in the same change.
- No new `unsafe` code unless the existing design requires it and the PR explains why.
- No new dependency without maintainer approval.

## 8. Build and validation

Setup is in `README.md`. In short:

- Copy `Directory.Build.props.default` to `Directory.Build.props.user` and set `GameLibsFolder` and `ModFolder`.
- Run `dotnet tool restore`.
- Build with `dotnet build ONI_Together.sln`.
- The first build generates `PublicisedAssembly/`; never edit or commit it.

Validation required:

- Build passes.
- Run the relevant in-game unit tests: open ONI's dev tools, then **Multiplayer → Unit Tests**. Test sources live in `ONI_Together/DebugTools/UnitTests`. This is not `dotnet test`.
- For sync, packet, protocol, or API changes, run a manual host + client smoke test with both sides on the same build.
- Report what you tested, what you did not test, and any remaining risk.

## 9. PR and definition of done

A PR is ready only when:

- The change is small and focused on one problem.
- The PR explains the problem, the approach, and the affected game systems.
- Every non-obvious ONI patch cites the decomp reference (`Type.Method`, file).
- Harmony patch targets use `nameof(Class.Method)` where possible.
- The validation above is described.
- AI assistance is disclosed, and the human contributor can explain every line.
- API changes link to Lyraedan's prior approval.
- `AGENTS.local.md` is not tracked or staged.
- No `bin/`, `obj/`, `PublicisedAssembly/`, decompiled source, game DLLs, or game assets are included.

## 10. Hard prohibitions

Never:

- modify the decompilation;
- commit, stage, or force-add `AGENTS.local.md`;
- commit decompiled code, game DLLs, extracted game assets, or `PublicisedAssembly/`;
- guess an ONI API, patch target, or game behavior instead of reading the decomp;
- change public API without Lyraedan's prior approval;
- change packet wire formats, the target game version, or dependencies without approval;
- use a hardcoded Harmony method-name string where `nameof(Class.Method)` works;
- replace whole game methods or copy game logic into the mod;
- reformat or refactor unrelated code in the same PR;
- submit a fully AI-generated PR;
- add AI co-author trailers or "Generated with ..." footers.

## 11. Stop and ask when

Stop before editing and ask the contributor when:

- the decomp path is missing from `AGENTS.local.md`, or the recorded build cannot be confirmed;
- the decomp is older than `TargetGameVersion`, or its build cannot be confirmed;
- a type, member, or behavior is not in the decomp;
- you cannot confirm that a member or behavior from a newer decomp exists in the target build;
- an API change is needed;
- a packet wire format or protocol change is needed;
- a new dependency or target-build bump is needed;
- the decomp contradicts existing repo assumptions;
- you cannot tell whether code runs on the host, the client, or both;
- `AGENTS.local.md` is tracked or staged;
- the task conflicts with this file or `LICENSE.md`.
