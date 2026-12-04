# Scoped-place UI acceptance cases

Status: implemented as seven real-source handler/control integration groups in
`WhereTests.cs`. Run with `run.ps1 -WhereOnly -SkipFixtures`.
Run `run-20260926-170233-862` reports **5 passed / 2 failed**, exit 1.
Creation/save/reopen and scoped persistence fail because the current backend
Save/Load omit where data. Later scoped autosave/recovery assertions are not
reached. Scope inspection, independent locals, validation/history atomicity,
binding-aware editing and the definition dialog pass. See `docs/CUT-UI.md`.
The earlier nine UI groups do not establish scope behavior.

Use the real CutModel/CutField and the UI's normal edit continuations. Do not add
a test-only scope interpreter or alter personal recovery/backend files.

1. Create a new composition through the UI. Save and reopen it, asserting meaningful
   global and local declarations are present and their resolved destinations match
   the actual timeline/track. Open a legacy field without silently changing its meaning.
2. Select a clip and its track; inspector names the original binding, resolved place,
   and global/local scope from the shared resolver. Undefined bindings identify the
   declaration or intention in an actionable message.
3. Edit global timeline and local track definitions through the definition-editor
   continuation. Independent local aliases with the same spelling remain independent.
4. Conflicting, duplicate, cyclic, or otherwise unsupported definitions are rejected
   according to the model's contract. Compare full field snapshots before/after:
   no partial mutation, no extra undo entry, and useful named status text.
5. Add media/title/track, then move, linked split, linked trim, delete, undo and redo.
   Assert declaration scopes and bindings survive or are updated by model helpers.
   An invalidating edit is rejected atomically with the affected name.
6. Save/reopen and autosave/recover the edited composition. Compare declarations,
   bindings, resolved placements and rendered model properties. Repeat history after
   reopen to ensure snapshots do not alias declaration lists.

Native input remains unavailable while Control is off. Handler integration tests
must be labeled as such and cannot replace native dialog/mouse acceptance.

The added sixth group drives the actual definition dialog controls through
WinForms: rejected apply leaves the dialog/project intact, cancel is inert,
and renaming a definition and its reference commits together and undoes once.

The seventh group renders the source thumbnail/preview with global and asset-local
bindings present, and verifies that the original composition scopes survive.
