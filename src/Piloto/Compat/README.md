# Compat — JavaScript semantics reproduced in C#

Namespace `Piloto.Compat`.

## What it does
Helpers that reproduce operations with JavaScript/V8 semantics (`trim`, `toLowerCase`, `\s` in regex, `JSON.parse`,
`JSON.stringify`, `===`, a `Set` of ids, the `await` resumption order, Unicode 17 tables) where Piloto's behavior was
defined with those semantics: prompts, protocols and text/JSON rules that must give exactly the same result. The
.NET equivalents diverge in edge cases. They depend on no other Piloto folder (only the BCL).

## Depends on
- BCL only (`System.Text.Json`, `System.Text`, `System.Net.Http`) — no Piloto folder

## Used by
- `Actions/*` (`ActionService`, `Map`, `Step`, `StepInput`, handlers) — `Trim`, `Lower`, `Re`, JSON and the Unicode 17 tokenization
- `Models/*` (`ChatClient`, `ChatStream`, `Gemini`, `GeminiWire`, `CodexServer`, `RealtimeLive`, `LocalServices`…) — wire
  JSON, `Utf8`, `SetKey`/`Key` of the RPC ids, `Await`, `Space`
- `Conversation/*`, `Voice/*`, `Agent/Agent`, `Desktop/*`, `Local/*`, `Connection/Providers`, `Bar/*`,
  `Settings/ConnectionSection`, `Infrastructure/Languages` — `Trim`, `Lower`, `Await` and JSON

## Files
| File | Contents |
|---|---|
| `Js.cs` | `Js` (partial): `Trim`, `Lower`, `Normalize`, `Space`/`Re`, `Parse`/`ParseValue`, `Utf8`, `StrictEquals`, `DeepStrictEquals`, `SetKey`/`Key`, `ToText`, `NumberText`, `MaxDepth`, `Await` |
| `Js.Stringify.cs` | `Js` (partial): `JSON.stringify` (`Stringify`, key order, escaping, numbers, depth), `ToNode`, `Json`/`Writer` |
| `Unicode17.cs` | `Unicode17`: tables generated from UCD 17.0.0 (Cased, Case_Ignorable, simple lowercase, L, Lu, Ll, Mn, N) and the `Is*`/`ToLower` queries |

## When to use each helper
| Operation with JavaScript semantics | Use | Instead of |
|---|---|---|
| `s.trim()` | `Js.Trim` | `string.Trim()` (.NET trims U+0085 and does not trim U+FEFF) |
| `s.toLowerCase()` | `Js.Lower` | `ToLowerInvariant()` (gets İ → i̇ and the final sigma wrong; Unicode 16 tables) |
| `s.normalize()` | `Js.Normalize` | `string.Normalize()` (throws on a lone surrogate) |
| regex with `\s` | `Js.Re(pattern)` or `Js.Space` | .NET `\s` (a different class) |
| `JSON.parse(text)` | `Js.Parse` (or `Js.ParseValue` for a value read from JSON) | `JsonNode.Parse` (throws on a repeated key, refuses a lone surrogate) |
| `JSON.stringify(x)` | `Js.Stringify` (`JsonNode` or any object), `Js.ToNode` to build nodes | `JsonSerializer` (escapes non-ASCII, replaces a surrogate with U+FFFD, different key order) |
| serializer/writer options | `Js.Json`, `Js.Writer` | the defaults (depth 64, strict escaping) |
| `await response.json()` | `Js.Utf8` + `Js.Parse` | `ReadAsStringAsync` (honors the header charset) |
| `a === b` with values read from JSON | `Js.StrictEquals` | `JsonNode.DeepEquals` |
| `util.isDeepStrictEqual` | `Js.DeepStrictEquals` | .NET structural equality (-0 equal to 0) |
| `Set` of RPC ids | `Js.SetKey` / `Js.Key` | the id's JSON text |
| `String(x)` / `"" + x` of a JSON value | `Js.ToText`; number: `Js.NumberText` | `ToString()` / `ToJsonString()` |
| `await` where order matters | `await Js.Await(task)` | `await task` (may continue synchronously) |
| `\p{L}`, `\p{N}`, `\p{Lu}`, `\p{Ll}`, `\p{Mn}` | `Unicode17.IsLetter/IsNumber/IsUpper/IsLowerLetter/IsNonspacingMark` | .NET `char`/`Rune`/`\p{…}` (Unicode 16) |

## Things to watch
- Behavior depends on these details: replacing a `Js.*` call with a .NET "equivalent" may change results and
  requires running the tests; in new code that needs the same semantics, use these helpers.
- `Js.Parse` limits the depth to `MaxDepth` (512) and turns any failure into `JsonException`.
- `Js.Await` uses `Task.Yield`: on the UI thread the continuation comes back through the message queue, like a later microtask.
- `Unicode17.cs` is generated: do not edit the tables by hand; a new Unicode version replaces the whole tables from the UCD.
