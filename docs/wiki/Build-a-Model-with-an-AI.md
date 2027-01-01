In Spanish: [Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA)

You describe a system in your own words, and an AI builds the model, runs it and tells you the result. If it is not connected yet, begin with [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI).

**The one thing to remember.** The danger is not that the AI fails. It is that it gives you a model that runs, looks right, and answers wrongly.
In [the study of SimuLean with AI agents](https://doi.org/10.48550/arXiv.2611.10602), 93 of 108 attempts gave a valid model. Of the other 15, 13 were of that kind, and nothing warned of it; two gave no model. So checking is part of the work.

**On this page:** [1. Describe](#1-describe) · [2. Ask what it takes for granted](#2-ask-what-it-takes-for-granted) · [3. Build in parts](#3-build-in-parts) · [4. Check the model](#4-check-the-model) · [5. Run](#5-run) · [6. Question the result](#6-question-the-result) · [Stop, and go on another day](#stop-and-go-on-another-day) · [What usually goes wrong](#what-usually-goes-wrong)

## The six steps

The six steps below are a loop: after the last, change one thing and go round again. The mistakes are caught in 2, 4 and 6, which people tend to skip.

Start each conversation with:

> Read AGENTS.md and work only with the SimuLean commands. We are going to build a model together.

## 1. Describe

Where you say nothing, the AI puts something reasonable, and it will not always ask. Fill in this, and write *"I don't know"* where you do not.

```text
THE QUESTION    What I have to decide, and between which alternatives.
WHAT GOES IN    What arrives, how often, regular or random. Are there several kinds?
THE STEPS       In order. For each: who or what does it, how many at once, how long
                it takes (least, usual, most).
THE WAITING     Where they wait, how many fit, who goes first, and what happens when it is full.
THE PEOPLE      How many, what they share, shifts and breaks.
WHAT GOES WRONG Failures, rework, people who leave.
THE TIME        The unit. How long a day is. Does it start empty?
THE MEASURES    What I want to know, with its exact meaning.
WHAT I KNOW     Real figures to compare with.
LEFT OUT        What I leave out on purpose.
```

An example, filled in:

```text
THE QUESTION    A room for blood tests. Is it worth having a third nurse?
WHAT GOES IN    Patients, at random, one every 4 minutes on average. All alike.
THE STEPS       1. Registration: one desk, one patient at a time; 2, 3 or 5 minutes.
                2. Blood sample: two nurses, one patient each; 5, 6 or 10 minutes.
THE WAITING     A room before each step. There is always space. First come, first served.
THE PEOPLE      One clerk and two nurses, always there.
WHAT GOES WRONG Nothing, for now.
THE TIME        Minutes. A day of 8 hours (480 minutes), which starts empty.
THE MEASURES    Mean wait before registration and before the sample, in minutes.
                Patients who finish in the day. How busy the desk and the nurses are.
WHAT I KNOW     About 120 patients come each day.
LEFT OUT        Walking, and the last patients still inside when the day ends.
```

## 2. Ask what it takes for granted

> Before building anything, tell me: how will you model each step, and with which element? What have you assumed that I did not say? What is missing or ambiguous? Do not build until I answer.

Each assumption you would not sign is a mistake avoided. When you agree:

> Write these assumptions in the model card.

## 3. Build in parts

> Build only the first step, from the arrivals to registration. Validate it, run one day and show me the numbers. Then stop.

A small part can be checked. A whole hospital at once cannot.

## 4. Check the model

Four checks, from the quickest to the best.

**Calculate it by hand, before you see the result.** In the example:

- Patients: 480 ÷ 4 = **120** a day.
- The desk takes (2 + 3 + 5) ÷ 3 = 3.33 minutes, and a patient comes every 4: busy 3.33 ÷ 4 = **83 %**.
- A nurse takes (5 + 6 + 10) ÷ 3 = 7 minutes, and there are two: busy 7 ÷ (2 × 4) = **88 %**. With three, **58 %**.

A day that starts empty comes out a little lower. A model that says 40 % is not this system.

**Read the model yourself.** *SimuLean ▸ Model Map* draws it, with its decisions in sentences. *SimuLean ▸ Model Check* lists problems. Compare with your description the unit of time (in `SimClock`, the Simulation Clock), every time, number of servers and queue size. Is there something you did not ask for?

**Try cases with a known answer.** No arrivals: nothing should come out. Every time fixed: no surprises. One step very slow: the queue should form there.

**Compare with the real thing.** The model should give something like last month's figures *before* you change anything. If you have none, have it built a second time, apart: a new conversation, or a classmate. Where the two differ, one is wrong.

Do not let the AI mark its own work: *"Is it right?"* gets you a *yes*. Ask for things you can see:

> List every element with its times, its capacity and where it sends the items, in a table, reading it from the model and not from our conversation.

> What would have to be true for this result to be wrong? Check each point in the model.

> Follow one patient through the model, with the time of each event.

## 5. Run

> Run 20 replications of 480 minutes with 2 and with 3 nurses, with the same seeds. Give me each measure with its 95 % interval, and tell me the seed, the length and the warm-up you used.

## 6. Question the result

This is what the example gives:

| | 2 nurses | 3 nurses |
|---|---|---|
| Wait before registration (min) | 7.4 ± 1.9 | 7.4 ± 1.9 |
| Wait before the sample (min) | 2.7 ± 0.9 | 0.0 |
| Patients who finish | 112 ± 4 | 113 ± 4 |
| Desk busy | 81 % | 81 % |
| Nurses busy | 82 % | 56 % |

The third nurse takes away a wait of under 3 minutes. The long wait is at the desk, which nobody had asked about. So ask:

> Where do patients wait most, and why? What would you change instead of adding a nurse? Try it.

## Stop, and go on another day

The next conversation will not remember this one. Before you stop:

> Save the model, and write in its card what we decided and what is left to do.

Another day, open the model in Unity (*Models ▸ My models*) and the agent in the same folder, and paste:

> Read AGENTS.md. Then read the open model and its card, and tell me what it represents, what it takes for granted and what is left. Change nothing yet.

Do the same when a conversation goes in circles: it is quicker than arguing.
If the agent stops half-way, nothing in Unity is lost: save with Ctrl+S, and go on later.

## What usually goes wrong

| What | How you notice |
|---|---|
| **The unit of time.** Minutes taken for seconds | The day ends at once, or almost nobody comes |
| **Rate and interval swapped.** "Every 4 minutes" becomes 4 a minute | The number of arrivals, against your hand calculation |
| **A mean without its spread.** Fixed times instead of random ones | There are hardly any queues |
| **Breaks and shifts.** The machine stops for the break, and its operator still counts as busy | How busy the people are, against your hand calculation. In the study, it was five of those 13 mistakes |
| **A queue size nobody gave.** The arrivals stop when it fills | Fewer arrivals than calculated |
| **A measure that is not yours.** The wait in one queue for the wait in all; those who arrived for those who finished | Ask how it is measured, element by element |
| **One run taken for the truth** | There is no ± beside the number |
| **It corrects one thing and changes another** | Compare its table of elements with the last one |
| **It agrees with you.** You suggest a cause, and it finds it | Ask *why* before you give your opinion |

## More

- For lecturers, what to ask of students who use an AI: [Running the class](https://github.com/simulean/SimuLean/wiki/Running-the-Class#ai-agents-in-class).
- What the agent itself reads: [AGENTS.md](https://github.com/simulean/SimuLean/blob/main/AGENTS.md) and [its workflow](https://github.com/simulean/SimuLean/blob/main/docs/agents/workflow.md).
- An error in its answers: [the list of errors](https://github.com/simulean/SimuLean/blob/main/docs/agents/errors.md).
- [Ten things that confuse people](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People): the AI falls into some of them too.
