# FEATURES 51-100 — the second catalog

Invented in the round-14 "one shot" continuation. Legend: ✅ implemented
(rounds 15-20), ⏳ backlog — none remaining.

## Memory & time (51-58)

- 51 ✅ (18) Memory search ranking (position prior + recency + importance)
- 52 ✅ (18) Topic index for fast recall by keyword
- 53 ✅ (18) Session digests auto-written every 15 cycles
- 54 ✅ (18) Re-encounter reinforcement (importance + strength)
- 55 ✅ (18) Ebbinghaus spacing (recalled traces decay slower)
- 56 ✅ (18) Episodic tags (names, places, weekday)
- 57 ✅ (17) Contradiction detection — a new "X is Y" that clashes with a
       known "X is Z" is flagged out loud, not silently stored
- 58 ✅ (18) Source attribution (taught vs worked-out citations)

## Language (59-67)

- 59 ✅ (19) Reading-level mode (simply-put trimmed answers)
- 60 ✅ (19) Language recognition + greeting back in kind
- 61 ✅ (20) Spelling correction with confidence labels (fold notes)
- 62 ✅ (20) Sentence-shape variety (rotating acks + promises)
- 63 ✅ (17) Question classification (what/why/how/who/when/where routing)
- 64 ✅ (20) Named-entity memory (remember-that + who-did-i-mention)
- 65 ✅ (16) Number-word comprehension ("twenty plus five")
- 66 ✅ (15) Abbreviation expansion (btw, fyi, asap, idk, tbh, imho, omg, brb)
- 67 ✅ (20) Verbatim-echo prevention audit (framed echoes)

## Reasoning (68-77)

- 68 ✅ (19) Analogy mapping (A is to B as C is to ?)
- 69 ✅ (19) Cause-effect chains walked from taught facts
- 70 ✅ (19) Hypothesis bookkeeping (H1, H2 with statuses)
- 71 ✅ (19) Steelman counter-arguments from taught facts
- 72 ✅ (19) Assumption listing (guesses logged on the record)
- 73 ✅ (19) Arithmetic step display (two-op working shown)
- 74 ✅ (19) Uncertainty labels (I think / I'm guessing)
- 75 ✅ (16) Unit conversion (km/mi, kg/lb, m/ft, °C/°F)
- 76 ✅ (16) Percentage math ("20% of 50")
- 77 ✅ (16) Date math (days until / days since)

## Social & self (78-87)

- 78 ✅ (19) Name recall for the speaker (offer + recall)
- 79 ✅ (15) Preference learning (likes and dislikes kept in a book)
- 80 ✅ (15) Empathy mirroring for sad news
- 81 ✅ (15) Celebration of good news
- 82 ✅ (16) Apology protocol on correction (once, cleanly)
- 83 ✅ (16) Patience tracking for repeated questions
- 84 ✅ (15) Gracious compliment response
- 85 ✅ (16) Joke feedback loop (laughter earns another; a groan changes it)
- 86 ✅ (19) Small-talk topic book (rotating openers)
- 87 ✅ (19) Polite boundary assertion (decline + alternative)

## Knowledge services (88-96)

- 88 ✅ (17) List-what-you-know output
- 89 ✅ (17) Comparison rendering (X vs Y from taught facts)
- 90 ✅ (19) Definition assembly from own knowledge
- 91 ✅ (17) Spaced-repetition quiz bookkeeping (least-recently-asked first)
- 92 ✅ (17) Quiz mode ("quiz me" → question → next-turn answer check)
- 93 ✅ (17) Conversation summary mode
- 94 ✅ (19) Progress reports (facts, memories, quiz score)
- 95 ✅ (17) Citation habit (answers credit what the user taught)
- 96 ✅ (18) Fact freshness labels (just now vs earlier)

## Input & self-check (97-100)

- 97 ✅ (15) Duplicate input detection
- 98 ✅ (15) Silence handling (empty input is real input)
- 99 ✅ (15) Breadth acknowledgment for very long input
- 100 ✅ (16) Arithmetic self-check path (compute twice, speak once)

## Design rules (carried from FEATURES.md)

Trained dialogues outrank built-ins; self-directed questions (quiz,
goals, monologue) answer outside the fallback band; guards (silence,
duplicates, breadth) outrank everything; arithmetic is computed twice
before it is spoken; contradictions are flagged, never silently replaced.
