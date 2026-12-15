# NashaLib/Notify

Outbound notifications, behind interfaces. A failed alarm delivery is itself an alarm; never swallow it (CLAUDE.md, "Safety-Critical Code"). The design, the measured Pushover behaviour and the tests are in [alarm delivery](../../../docs/architecture/notify/alarm-delivery.md).

- `Pushover/`: `PushoverClient` (the Pushover API over an `HttpClient` with the standard resilience handler; the application token read from the secret store on every call), its options and limits, and the failure kinds (`PushoverFailure`).
- `Alerts/`: the informational alarm email (`AcsAlertMailer`, `InMemoryAlertMailer`), `TestAlarmService` and the stored test alarm record, and `IAlertRecipients` (who can be alerted, implemented with the people stores).
- `Domain/`: the pure state machines `TestAlarmMachine` and `EscalationMachine` ((state, event, time) to next state and actions, no I/O). `EscalationMachine` is not wired to any alarm source yet.
- `NotifyServices.cs`: `AddNashaNotify`, called by `AddNashaApi`.

The secret stores are in `Common/SecretStore/` (never a folder called `Secrets`: `.gitignore` ignores `secrets/`).
