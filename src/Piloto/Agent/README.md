# Agent — agent mode: goal, limits, plan and continuation loop

Namespace `Piloto.Agent`.

## What it does
A typed or spoken request becomes a goal that runs
as a loop of model turns: a short plan, one step at a time, a check of the new screen after each action and the next
step, until the model answers `STATUS: done`/`ask`/`blocked` or a step or time limit is reached.
This folder only counts, limits, keeps the plan and decides whether to continue; every action still goes through the executor and the
guard (`Actions`). It also defines the protocol with the model: the agent instructions, the `STATUS:` line and the extension of the
desktop tool (`plan` field, `drag` and `window` actions).

## Depends on
- `App/PilotService`, `App/PilotServices` — service base (config, `OnUi`, `Post`, status, log) and access to the other services.
- `Connection/ConnectionService` — active provider, live client, `Busy`, `StopChat`.
- `Actions/ActionService`, `Actions/StepRules` — command count, `StopAll`, `WatchEscape`; `MaxPath` of the `drag` schema.
- `Conversation/ConversationService` — `GoalProgress` of a delegated goal.
- `Models/ILiveClient`, `Models/LocalServices` — client that receives the continuation turn; reading the plan's JSON text.
- `Infrastructure/I18n`, `Compat/Js` — translated messages; `Trim` with JS semantics.

## Used by
- `Actions/ActionService.Requests` — `AgentStep` (Act), `AgentContinues` (Done), `AgentText`, `EndGoal`.
- `Connection/ConnectionService` — `AgentGoal.Instructions` in the prompt, `AgentPlan` as a callback, `BeginGoal`/`EndGoal`.
- `Models/ChatClient`, `Models/GeminiWire`, `Models/LocalVision` — `AgentGoal.Tool`, `Extend` and `PlanSchema` in the tool.
- `Conversation/GeminiVoice`, `Conversation/ConversationService.Delegation` — `AgentGoal.Actions` text; delegated goals.
- `Bar/PlanView`, `Bar/CapsuleBar`, `Bar/BarStatus` — show `ShownPlan` and `AgentState`.
- `App/BarWindow` — calls `Tick` on the 40 ms timer.
- `Settings/AgentSection` — `ApplyAgentSettings` (mode, steps, minutes, control hints).

## Files
| File | Contents |
|---|---|
| `Agent.cs` | `AgentGoal` (count, limits, plan, `ParseReply`/`STATUS`, instructions and tool schema), `PlanItem`, `PlanStatus`, `Outcome`, `AgentLimitException` |
| `AgentService.cs` | `AgentService`: the bar's agent mode — preferences, current goal, shown plan and the loop that continues turns |

## Things to watch
- It only runs on clients that replan after each tool result (`AgentService.AgentClient`: chatgpt, openrouter,
  vercel, custom, ollama, studio); Gemini, Realtime and MiniCPM do not run the agent loop.
- Limits (constants in `AgentGoal`, `Agent.cs`): **30 steps** (`DefaultSteps`; 1 to 200) and **5 minutes**
  (`DefaultMinutes`; 1 to 60), plus at most 2 consecutive continuations without a new batch (`MaxIdleContinuations`). They come from the
  `agentSteps`/`agentMinutes` preferences (`AgentService.AgentSteps`/`AgentMinutes`, which use the default when the key
  is missing or not a number), saved by `AgentService.ApplyAgentSettings` from `Settings/AgentSection`; agent
  mode (`agentMode`) is on by default.
- Where the limit is checked: **steps and time** in `AgentGoal.Step` (called by `AgentService.AgentStep` in the
  `Act` callback, before the batch runs; throws `AgentLimitException` with "Paused after N steps…"/"…min…"); **time while the model
  thinks** in `AgentService.Tick` (the `BarWindow` 40 ms tick: `AgentGoal.Expired` → `ActionService.StopAll`); and
  `AgentGoal.Continues` does not start another turn when a limit ran out (`AgentService.AgentContinues`, in the `Done` callback).
- A model batch is counted **before** it runs (`AgentGoal.Step`); a client's local step does not count.
- A spoken request starts its goal on the first plan or batch (`NewLazyGoal`), not in `BeginGoal`.
- The `STATUS:` line is protocol: it is never shown (`AgentText`, including during streaming).
- `AgentGoal`'s `Changed` may fire off the UI thread; `AgentService` forwards it with `OnUi`.
- In `Agent.cs`, the members of the `PlanStatus` and `Outcome` enums are on a single line; they are described in the enum's `///`.
