# FEATURES3.md — Round 22: the fleet (50 micro-modules) + 6 addons

**STATUS: 50/50 modules ✅ · 6/6 addons ✅ · C# + CognifyPy mirrored.**
All 50 register through `MindBuilder` (`with_*` / `With*`) and answer as a
last-resort band: they fire only when no dialogue, no reasoning answer, no
knowledge lookup and no arithmetic answered first — an exact ask beats a
fuzzy guess, never an override. Deterministic rotation everywhere (same
input sequence → same replies), so tests are stable without a random
source. Tests: `tests/test_fleet.py` (python), `tests/Cognify.Tests/
FleetTests.cs` (C#).

## The fifty (registry order)

| # | Module | Builder method | Trigger → behavior |
|---|--------|----------------|--------------------|
| 1 | rhyme-book | with_rhyme_book | "rhyme with cat" → hat, mat, sat, bat |
| 2 | opposite-book | with_opposites | "opposite of hot" → cold |
| 3 | synonym-book | with_synonyms | "another word for happy" → glad, joyful… |
| 4 | translator | with_translator | "how do you say hello in spanish" → hola (ES/FR/DE/IT, 8 phrases) |
| 5 | acronym-meanings | with_acronym_meanings | "what does NASA stand for" → real expansions (10) |
| 6 | capital-cities | with_capital_cities | "capital of France" → Paris (12 real) |
| 7 | currency-book | with_currency_book | "currency of Japan" → the yen (13 real) |
| 8 | language-book | with_language_book | "what language do they speak in Brazil" → Portuguese (12 real) |
| 9 | emoji-book | with_emoji_book | "emoji for coffee" → ☕ (16) |
| 10 | zodiac-book | with_zodiac | "zodiac sign for march 15" → Pisces (real date ranges) |
| 11 | birthstone-book | with_birthstones | "birthstone for april" → diamond (12 real) |
| 12 | color-mixing | with_color_mixing | "what do red and blue make" → purple (8 real mixes) |
| 13 | metaphor-book | with_metaphors | "metaphor for love" → a fire that warms and burns (8) |
| 14 | simile-book | with_similes | "simile for brave" → as brave as a lion (8) |
| 15 | morse-code | with_morse | "morse code for sos" → … --- … (A-Z, 0-9, real table) |
| 16 | spelling-bee | with_spelling_bee | "spell elephant" → e-l-e-p-h-a-n-t - 8 letters |
| 17 | leetspeak | with_leetspeak | "say elephant in leetspeak" → 3l3ph4n7 (a4 e3 i1 o0 s5 t7) |
| 18 | pig-latin | with_pig_latin | "pig latin for elephant" → elephantway (cluster rules) |
| 19 | backwards | with_backwards_speaker | "say python backwards" → nohtyp |
| 20 | acronym-maker | with_acronym_maker | "acronym for mind built with code" → MBWC |
| 21 | letter-counter | with_letter_counter | "how many letters in elephant" → 8 letters |
| 22 | word-counter | with_word_counter | "how many words in the quick brown fox" → 4 words |
| 23 | palindrome-check | with_palindrome_check | "is level a palindrome" → yes (punctuation-insensitive) |
| 24 | pluralizer | with_pluralizer | "plural of leaf" → leaves (rules + 7 irregulars) |
| 25 | shouter | with_shouter | "shout hello there" → HELLO THERE! |
| 26 | whisperer | with_whisperer | "whisper HELLO THERE" → … hello there. |
| 27 | reading-time | with_reading_time | "reading time for <text>" → words/200 minutes |
| 28 | roman-numerals | with_roman_numerals | "roman numeral for 49" → XLIX; "what is XIV in numbers" → 14 (both ways, 1-3999) |
| 29 | binary | with_binary | "binary for 42" → 101010; "what is 101010 in decimal" → 42 |
| 30 | prime-check | with_prime_check | "is 97 prime" → yes; "prime factors of 84" → 2 × 2 × 3 × 7 |
| 31 | gcd-lcm | with_gcd_lcm | "gcd of 12 and 18" → 6; "lcm of 4 and 6" → 12 |
| 32 | percent-of | with_percent_of | "what percent of 120 is 30" → 25% |
| 33 | tip-calc | with_tip_calc | "tip on a 40 dollar bill at 15 percent" → 6.00, total 46.00 |
| 34 | split-bill | with_split_bill | "split 90 dollars between 4 people" → 22.50 each |
| 35 | age-from-year | with_age_from_year | "born in 1990" → turns N in <current year> |
| 36 | weekday-of | with_weekday_of | "what weekday was 2024-01-01" → Monday |
| 37 | days-between | with_days_between | "days between 2024-01-01 and 2024-03-01" → 60 days |
| 38 | date-today | with_date_today | "what is the date today" → from the mind's clock |
| 39 | note-keeper | with_note_keeper | "note to self: buy milk" stored; "what are my notes" numbered |
| 40 | list-book | with_list_book | add / show / remove / clear a personal list |
| 41 | pronoun-book | with_pronoun_book | "my pronouns are they/them" stored + recalled |
| 42 | riddle-book | with_riddle_book | 5 classic riddles; "answer" reveals; guesses judged |
| 43 | number-guess | with_number_guess | 1-100 higher/lower game; survives pronoun rewriting ("is it 42") |
| 44 | nickname-forge | with_nickname_forge | "nickname for alexandra" → Lexi (8 real + rule) |
| 45 | joke-book | with_joke_book | 6 clean jokes, rotating |
| 46 | pun-book | with_pun_book | "pun about time" → unwind (6 topics) |
| 47 | magic-8ball | with_magic_8ball | the 8 ball's verdicts (8 classic answers) |
| 48 | dice-roller | with_dice_roller | "roll a dice" / "roll 3 dice" → deterministic sequence |
| 49 | coin-flipper | with_coin_flipper | "flip a coin" / "flip 4 coins" → heads/tails tally |
| 50 | rock-paper-scissors | with_rock_paper_scissors | "rock paper scissors rock" → judged hand |

## The six addons (existing modules, both forks)

| Addon | Where | What |
|-------|-------|------|
| KB access tracking | `KnowledgeBase` | `touch` / `most_accessed(n)`; `about()`/`Query()` count subject accesses automatically |
| Tool audit | Mind / `InvokeTool` | `_tool_log` + `tool_audit()` / `ToolAudit()` — invocation counts |
| Emotion stimulus bias | `EmotionalState` (python) | `apply_bias(text)` — explicit, additive nudges from known words |
| Confidence trend | Mind | `_confidence_log` + `confidence_trend()` / `ConfidenceTrend()` — last-10 vs earlier |
| Stats snapshot | Mind | `stats_snapshot()` / `StatsSnapshot()` — cycles, facts, memories, fleet, tools |
| Induction toggle | Mind | `set_induction(bool)` / `SetInduction(bool)` — runtime reasoning switch |

## Band wiring notes (the hard-won details)

- The fleet band sits ahead of the knowledge/boundary and fuzzy reasoning
  chains; the round-8 contract still guards confident `ctx.answer`s, and a
  WEAK (< 0.6) engine answer never blocks a fleet reply.
- The C# coref resolver's "resolved pronoun" note is bookkeeping, not an
  answer — the fleet may still speak for a resolved turn.
- Fleet replies are exempt from the length governor and the verbatim-echo
  audit: morse dots and roman numerals are payload, not prose.
- The vocabulary fresh-word weave skips fleet-triggered turns — a fleet
  ask is already answerable; the cycle is not spent learning its words.
- Boundary exclusions (python round-13 list) carry the question-form
  fleet markers so "what does NASA stand for" never becomes an honest
  unknown-topic reply.

Round 22 of the running count; see ROADMAP.md P14.

---

# Round 23: the merged code capability + agent addons

**STATUS: merge ✅ · 6/6 addons ✅ · C# + CognifyPy mirrored.**
`WithCodingAgent()` and `WithCode()` are now ONE capability: either
method (and `enable_coding_agent()` / `enable_code()` in CognifyPy)
enables the code module AND the coding agent; `Without("code")` and
`Without("coding_agent")` both clear the pair. The band loop routes
through the same AgentMode runner the public API uses, so the band path
and `RunTask()`/`run_task()` behave identically — this also repaired the
historical CodingAgent_ClassTask casualty. Agent replies are exempt from
the length governor: the code draft is the artifact, not prose.

## The six addons (Cognify.CodingAgent.AgentAddons / cognify.capabilities.agent_addons)

| Addon | What |
|-------|------|
| AgentMode | plan → draft → audit → revise → verify → report; step budget (6); honest verify — the CognifyPy twin runs the real compile() gate |
| PatchJournal | every agent run recorded (cycle, action, summary); `last_patch()` |
| WorkspaceMap | files written by the agent: name → (language, lines); `summary()` |
| ReviewNotes | audit findings → "Review note: …" lines; clean draft gets a clean note |
| TestReportParser | pytest/unittest output → (passed, failed, errors, verdict) |
| CommandAllowlist | default-deny run list; `allow`/`revoke`/`verdict_for` ("report-only" verdicts) |

Tests: `tests/test_code_agent.py` (12 green), `tests/Cognify.Tests/AgentMergeTests.cs`
(11 green). Targeted regression: 60/60 (agent + fleet + MindBuilder +
CapabilityPack). Python full rounds-10-22 regression: 0 failures.

---

# Round 24: 44 llama.cpp-compatible addons on the merged code capability

**STATUS: 44/44 implemented ✅ · C# + CognifyPy mirrored · 15 tests per fork.**
`WithCode()` now carries a `LlamaBundle` (Cognify.CodingAgent.CodeAddons44 /
cognify.capabilities.llama_addons) inside the AgentBundle as `.Llama` /
`.llama`. Every addon is pure-local and emits artifacts the llama-server
toolchain consumes directly — no cloud calls anywhere.

| Group | Addons |
|-------|--------|
| prompt/context (8) | context budget (fits/overflow + n_predict fix), chat-template shaper (llama3/ChatML/Mistral), system-prompt builder, prompt trimmer, stop sequences, token estimator, KV-cache key, overflow guard |
| sampling (8) | profiles (code/chat/brainstorm), repeat penalty, deterministic seed, max-tokens by task, min_p tuner, logit bias, mirostat, streaming hint |
| GGUF/model (8) | quant advisor, GGUF metadata spec, RAM budget, GPU-layer planner, thread planner, batch size, model registry, context-window validator (RoPE warning) |
| server ops (10) | /health probe, endpoint catalog, /completion + /v1/chat/completions + /embedding JSON builders, launch-command builder, port picker, flag reference, keep-alive, parallel slots |
| agent glue (10) | fence extractor, completion→patch note, greedy mode, ctx reserve policy, hallucination gate, retry sampler, token ledger, local-first routing, model card, smoke-test script |

Tests: `tests/test_llama_addons.py` (15) + `tests/Cognify.Tests/LlamaAddonsTests.cs` (15).
Regression: C# 76/76 (llama + agent + fleet + MindBuilder + CapabilityPack),
python 29/29 (llama + code agent). The **250-addon invention catalog** for
every other module lives in FEATURES4.md.
