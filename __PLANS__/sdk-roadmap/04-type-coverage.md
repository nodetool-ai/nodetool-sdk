# SDK type coverage improvements

Goal: make every easy, useful NodeTool datatype work as a typed C# and vvvv
value, while keeping genuinely dynamic or opaque values as explicit fallbacks.
This is not a 100% coverage project.

Initial reference-server audit (2026-08-25): 3,438 nodes exposed 162 unique
type tokens across 29,256 input, output, and nested occurrences. Of those, 54
tokens were unrecognized and 5 were deliberately generic. The committed
signature-level inventory now keeps later improvements and regressions visible.
After this implementation pass, the same server reports 21 explicit unsupported
signatures across 44 uses, down from 53 signatures across 219 uses in the first
signature-level audit. The remaining set is stream-specific or lacks a complete
field schema in the checked-in type sources.

## Phase 1 - Make coverage visible

- [x] Add a portable SDK type-classification result: native, portable contract,
      generated DTO, dynamic enum/model, intentional generic value, or
      unsupported.
- [x] Add a read-only coverage command that audits recursive node metadata and
      emits JSON plus a short Markdown report; cover workflow projections with
      the same classifier and parity tests.
- [x] Report the CLR type, input/output counts, and example nodes for every
      token; enforce node/workflow mapping agreement with shared-policy tests.
- [x] Commit a baseline for the standard NodeTool distribution and fail CI only
      when a new token is unclassified or an existing typed token regresses to
      `Object`.
- [x] Surface the same summary through a small vvvv diagnostics node; keep the
      inventory and classification logic in the base C# SDK.

## Phase 2 - Fix the easy, high-value mappings

- [x] Replace the separate node/workflow semantic switch policies with one portable
      mapping policy, followed by thin VL-specific projections.
- [x] Map NodeTool `date` to `DateOnly` with tested wire conversion in both
      directions.
- [x] Map NodeTool `datetime` to `DateTimeOffset`, preserving offset and defining
      explicit behavior for the optional named timezone.
- [x] Distinguish arbitrary JSON objects from JSON asset references: map `dict`
      and record-like JSON to a portable `JsonNode`/`JsonObject` representation,
      and give `json` references a typed portable SDK contract.
- [x] Add minimal vvvv JSON helpers for parse, serialize, get, and set so typed
      JSON pins are usable without falling back to `Spread<Object>` patterns.
- [x] Review generated DTO mappings used by the live server and promote simple,
      stable value types such as color or image size when their wire schema is
      complete and conversion is mechanical.
- [x] Add catalog DTOs for stable named record types already described by package
      schemas or manifests; start with frequently used FAL records such as
      `LoRAInput`, `RGBColor`, `BoxPrompt`, and `PointPrompt`.
- [x] Build and verify `Nodetool.Types`; keep schema-backed provider records in
      its catalog and leave server names without a field schema explicit in the
      coverage report.

## Phase 3 - CI and regression checks

- [x] Add round-trip tests for every new portable conversion: wire value -> C#
      value -> equivalent wire value.
- [x] Add shared mapping tests proving identical metadata produces compatible
      node and workflow pin types.
- [x] Add VL mapping/factory-boundary tests for scalar, optional, input, output,
      and `Spread<T>` forms of date/time and JSON, plus a catalog provider
      record.
- [x] Store a compact, deterministic type-inventory fixture derived from the
      standard NodeTool distribution; do not fetch a live server in normal PR
      CI.
- [x] Run classification, node/workflow parity, and conversion tests in the
      existing C# test job instead of adding a separate CI workflow or service.
- [x] Make CI fail with a readable token-and-example-node message when a new
      unclassified type appears or a typed mapping becomes `Object`.
- [x] Keep the full live-server coverage command as a local or release-time
      verification step so plugin/package differences can be inspected without
      making ordinary PR checks environment-dependent.
- [x] Keep `any` and mixed unions as intentional fallbacks, and schema-less
      provider values as explicit unsupported entries, with names and example
      nodes in the coverage report.
- [x] Run the complete C# suite, build the VL package, and compile the source and
      isolated package documents without modifying `Test.vl` automatically.
- [ ] Smoke-test the new pins manually in vvvv 7 and 8.

## Completion criteria

- [x] Every reference-server token is classified; unresolved schemas remain
      explicit unsupported entries rather than silent `Object` pins.
- [x] No known easy/schema-backed type silently becomes `Object`.
- [x] Intentional fallbacks are visible and do not fail CI merely for existing.
- [x] Individual nodes and workflows use the same portable type decision.
- [x] Base C# owns reusable contracts and conversions; `Nodetool.SDK.VL` owns
      only vvvv-native pin types, editors, and helper nodes.
