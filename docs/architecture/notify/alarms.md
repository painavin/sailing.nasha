# Alarms

> Feature: [Alarm rules and escalation](../../features.md#alarm-rules-and-escalation), [Alarm delivery](../../features.md#alarm-delivery).
> Last updated: 2026-12-21 (the float plan feature entry is now a Locker guide; this document still holds the float plan overdue alarm, see the open items). Earlier: 2026-12-20. Safety-critical. The sending side is built ([alarm-delivery](alarm-delivery.md)); the alarm sources, the watchdog and float plans are **planned**: this document is the design they are built to, taken from the feature, not from code. Anything here marked "planned" does not exist yet. Every change to safety logic needs xUnit tests for a missed acknowledgement, a late or duplicate event, a clock jump, the boat going offline and a value on the threshold.

Code today: `Libs/NashaLib/Notify/Domain/EscalationMachine.cs` (not wired to any source), `Libs/NashaLib/Notify/Domain/TestAlarmMachine.cs` (the test alarm), `Libs/NashaLib/Notify/` (Pushover, recipients).

## 1. Two independent paths

The boat's own alarms on board are the first line and may also alert the phones directly through the same Pushover application (client side, later). The server raises the alarms only it can see, chiefly "boat gone silent". Each path covers the other's blind spots, so neither depends on the other.

Until the server's alarms are built and reviewed, the boat's own alarms are the only alarm path. An alarm that cannot be delivered is itself an alarm; never catch and swallow an exception on an alarm path.

## 2. The alarm as a state machine (planned)

All alarm logic is a plain state machine in `NashaLib/Domain`: `(state, event, time) -> next actions`, with an injected clock and no I/O; timers and Durable orchestrations only drive it.

- **States:** Clear, Raised, Acknowledged, Escalated (to person N), DeliveryFailed, Clearing (held by hysteresis).
- **Events:** a reading crosses a threshold; a reading returns inside the threshold; an acknowledgement; the escalation time passes; a delivery outcome (sent, failed, receipt expired); the source goes silent.
- **Hysteresis:** an alarm clears only after the reading has stayed inside its threshold for a set gap, so it does not flicker; a value exactly on the threshold has one defined side, covered by a test.
- **Severity** decides the Pushover priority (emergency repeats until acknowledged; low or normal for everyday updates) and whether quiet hours apply (quiet hours only ever suppress low-priority alarms).
- **History:** every transition is stored with its time, the person acted on and the outcome, and is audited.

## 3. Escalation (built as a machine, not wired)

`EscalationMachine` (`Libs/NashaLib/Notify/Domain/`, plain state machine, injected clock, no I/O): send to person 1; when the receipt's time plus `EscalateMinutes` passes with no acknowledgement (or Pushover says the receipt expired, or the send failed), cancel that receipt and send to the next; when the list is exhausted the result is DeliveryFailed, which is itself an alarm (the machine emits `RaiseDeliveryFailureAction` with the vessel and the people tried, once; the mail fallback in section 5 is not built). The order is Navin, Shannon, then a third contact (who that is remains open). The timing rules are in [alarm-delivery, emergency timing](alarm-delivery.md#11-emergency-timing-and-escalation).

Three rules, each with its Why (Navin, 2026-12-20):

- **An acknowledgement from anyone on the list stops the alarm**, even from a person the machine has already escalated past. Every receipt still open is cancelled (the acknowledging person's own is not), every send still in flight with no receipt is cancelled by tag, and nobody is rung further. A person who was never rung, or an id that is not on the list, never stops it. An acknowledgement after DeliveryFailed does not reopen the run: it is kept as `LateAcknowledgedPersonId` and a `RecordLateAcknowledgementAction` for the audit, once. *Why:* someone answered, so the alarm is taken; ringing the others on would be noise, and ending as DeliveryFailed after an answer would be false. *Was:* only the person being rung could acknowledge.
- **A lost "sent" event cannot stall the escalation.** With no receipt the deadline runs from when the send started (`SendStartedAt`): a timeout on or after it acts like a failed send (cancel by tag, then the next person, or DeliveryFailed); one before it is ignored. *Why:* a missing event must never leave an alarm silent.
- **A send of unknown outcome (a timeout, a 5xx) does both**: anything sent to them is cancelled by that person's own tag (no receipt exists in that case), the next person is rung at once (no waiting for the escalation time), and the in-doubt person is rung once more (the `AlarmSendUnknown` event; each person is retried at most once, so it cannot loop; if the retry is also unknown, nobody further is rung). For the **last** person there is no next one, so the retry is in place: the actions are `[CancelByTag, Send attempt 2]`, and if that is unknown too the run is DeliveryFailed. The HTTP client keeps `NoRetry`; both attempts are audited by the driver. *Why:* a possibly ringing phone must be silenced, yet the alarm must reach someone now and still try the first person again. *Rejected:* waiting out the escalation time, or retrying only.

What the machine checks and gives its driver (all pure; no I/O):

- **Start** refuses an empty list, a blank person id, a person on the list twice, a zero escalation time and a missing vessel id.
- **Attempt numbers:** `SendAction`, `AlarmSent`, `AlarmSendUnknown` and `AlarmSendFailed` carry an attempt (1 for the first send to a person, 2 for the retry), so a late "sent" of the first attempt is cancelled and never taken as the retry's receipt.
- **A send answered with no receipt** counts as failed: it may have rung, so the machine cancels by that person's tag before it goes on (for a retry too).
- **Late reports:** a late `AlarmSendUnknown` for a finished run, or for a person already escalated past, is answered with `CancelByTag` for that person (the tag is per person per run, so repeating it is harmless); a late `AlarmSent` is cancelled by its receipt. A report for a person who holds a live receipt, or whose retry is in flight, is ignored so it cannot silence it.
- **Driver rules** (stated here once): the `Doubt` field of `AlarmSendFailed` is ignored by the machine, so only the `AlarmSendUnknown` event starts the in-doubt handling and the driver must send that event for a send of unknown outcome; a second, different receipt for a person who already holds one is cancelled and the first kept; feed a trusted, monotonic clock, never a wall-clock reading that can jump (the machine keeps the latest time it has seen, so a forward jump escalates early and the next deadline then waits until real time catches up; this is deliberate and pinned by a test); run each step's actions in order, never in parallel; set the timer from `EscalationState.NextDeadline` and send `AlarmTimeout` then; poll **every** receipt in `EscalationState.Receipts` until the run is finished, including those of people already escalated past, because an acknowledgement from them still stops the alarm.
- **Accepted:** cancelling a send that is still in flight relies on its late "sent" or "unknown" event arriving; if that event is lost, it rings until Pushover's own expiry (at most the escalation time); a send already in flight to someone else can still reach Pushover after an acknowledgement (one notification; the cancel stops the repeats); the deadline restarts when "sent" arrives (`SentAt`), so a queued event or a late timer can lengthen a person's ring slightly.

The machine is not wired to a real alarm source; the test alarm (`TestAlarmService`, `TestAlarmMachine`) is unchanged and keeps its own rules.

## 4. Alarm types (planned)

| Group | Alarms | Source |
|---|---|---|
| Location | anchor drag; boat moved outside its marina area (theft) | boat's own watch first, the server's independent check second |
| Bilge | pump running more often than set; high water | Signal K |
| Power | shore power lost; batteries low (house bank and both starter batteries monitored separately) | Signal K |
| Conditions | wind above a set speed; heel above a set angle; fridge or freezer temperature | Signal K |
| Engine room | smoke, CO, heat (supplementary; never replace alarms on board) | sensors |
| Link | boat gone silent | server watchdog |
| Passage | float plan overdue | server timer |
| Records | maintenance or expiry due | server timer |

Thresholds are settings. Context reduces false alarms: for example, where shower or sink water drains into the bilge, bilge-pump runs are compared with use of the freshwater pump.

## 5. The server's own alarms (planned)

- **Boat gone silent (watchdog):** a timer reads the last check-in time; no check-in for longer than the configured time raises the alarm. **Offline on purpose** (for example Starlink off overnight) suppresses it for a set time and can be snoozed; the suppression expires on its own and is never silent about it.
- **Anchor watch:** the boat's own watch is primary and sends to the phones directly; the anchor point is set and cleared only in the boat's own UI, never from the website.
  - The server shows the watch's state (see boat state in the architecture's boat contract) and forwards the boat's alarms. It also runs an independent check on the position stream and, when it trips, alerts both phones labelled as from the server.
  - Left open on purpose: what the boat sends (the Signal K `navigation.anchor.*` paths are only a proposal), the check's rules and thresholds, and whether the server's check alerts at all.
  - The server's check is a plain state machine in `NashaLib/Domain` with its thresholds tuned on real tracks, tested and reviewed by a separate agent before it ships; the anchor paths and the alarm history are always recorded, never filtered by the Signal K path choice.
- **Boat-raised alarms:** alarms raised on the boat arrive as Signal K `notifications.*` and are sent on to the phones.
- **Float plan overdue:** before a passage an Editor enters the destination, expected arrival and people aboard; if the boat has not arrived by that time plus a margin the server alerts a chosen Lookout.
  - The Lookout role and the emergency page (MMSI, call sign, EPIRB ID, hull description, life raft and safety gear, people aboard, medical notes, emergency contacts, a link to the current float plan and the latest position) are planned.
- **Delivery-failed fallback:** when an alarm cannot be delivered by Pushover, mail the people on the list (not built; the machine already emits `RaiseDeliveryFailureAction` for a driver to act on, [section 3](#3-escalation-built-as-a-machine-not-wired)).

## 6. What must not happen

An alarm is never weakened or disabled, and the people who receive alerts never change, as a side effect of other work. Assistants (a later MCP connector) can never turn off or weaken an alarm or change recipients. A broken alarm path must never go unnoticed: the weekly test alarm (the button is built, the timer is not) and a separate alert when nobody acknowledges a test close that loop ([alarm-delivery, the test alarm](alarm-delivery.md#10-the-test-alarm)).

## 7. Known gaps in the sending path

The sending side ([alarm-delivery](alarm-delivery.md)) passed the independent safety, privacy and security checks (the verdicts were "safe with changes" and "safe to rely on"), and the problems found then are corrected. These remain.

- **Test alarm with no recipients:** when `Nasha:Alerts:Recipients` is unset, `TestAlarmService.cs:154` throws `InvalidOperationException` (a 500). The alarm path must still fail loudly; only the Owner's test should get a plain validation message. Needs a test with the list unset.
- **To check with a real send:** `PushoverClient.cs` (lines 277 to 280) treats `user: "invalid"` as a dead key and clears it for good; Pushover may say that for a valid key with no active devices.
- **A real alarm must tag each send per person per run**, as the test alarm does (rule in [alarm-delivery](alarm-delivery.md#102-the-service)), so a cancel by tag never reaches another person's open receipt.
- **Accepted, low:** sends run one at a time (about 250 seconds for five people against the roughly 230 second limit); a pending cancel blocks a new test for about 10 minutes; display names stay in audit entries and the last five stored test alarms after `--erase`; the signed-out return URL carries `pushover_user_key` until the page strips it; wording nits in the audit and the mailer.

