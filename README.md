# Optimizer persister

The worker consumes two durable RabbitMQ queues:

- `optimizer.history` (`RabbitMq:QueueName`): existing optimizer session and request history events.
- `optimizer.fielddata` (`RabbitMq:FieldDataQueueName`): field measurements and customer availability.

Each field measurement is a JSON object with `Station`, `Variable`, numeric `Value`,
`Type`, and `Timestamp` (an ISO 8601 date/time with time-zone offset). For customer
measurements, also supply `Customer` as the customer number already stored in
`customers.CustomerNumber`:

```json
{
  "Station": "Station01",
  "Variable": "PowerWatt",
  "Value": 22.4,
  "Type": "CustomerMeter",
  "Timestamp": "2026-10-11T12:00:00+02:00",
  "Customer": "12345"
}
```

`Type` must be one of `CustomerMeter`, `PvYield`, `StationConsumption`,
`DirectLinePower`, `Schaltzustand`, `DirectLineTotalConsumptionWatt`, or
`HouseTotalConsumptionWatt`. The two total-consumption types require
`Variable = TotalConsumptionWatt` and a `Customer` number; they are stored as
separate customer-linked measurements in `optimizer_field_data`. For example:

```json
{
  "Station": "Kunde_1",
  "Variable": "TotalConsumptionWatt",
  "Type": "DirectLineTotalConsumptionWatt",
  "Customer": "12345",
  "Value": 1306.75,
  "Timestamp": "2026-12-10T12:48:15+01:00"
}
```

Send `Type = HouseTotalConsumptionWatt` for the house total in the same format.
Omit `Customer` for PV yield, station consumption, and direct-line power.
Use `Variable` to identify the measured quantity and its unit; the persister
does not convert values.
The worker resolves the customer number to the existing customer ID, stores the
measurement in `optimizer_field_data`, and normalizes its timestamp to UTC.
Messages with invalid values or unknown customers are retried up to
`RabbitMq:MaxRetryCount` and then rejected without requeue.

For customer connection status, send `Type = CustomerMeter`,
`Variable = RequiredPowerWatt`, the customer's number in `Customer`, and
boolean `Valid` on the same `optimizer.fielddata` queue:

```json
{
  "Station": "Station01",
  "Variable": "RequiredPowerWatt",
  "Type": "CustomerMeter",
  "Customer": "12345",
  "Timestamp": "2026-10-11T12:00:00+02:00",
  "Valid": false
}
```

`Valid: true` means connected; `Valid: false` means disconnected. `Value`
may be omitted for either status. A finite `Value` is stored as a measurement
only when `Valid` is `true` (or absent, for older messages). Status messages
are stored in the separate `customer_availability` table: one interval per
customer and state, with `StartedAtUtc`, `LastObservedAtUtc`, and `EndedAtUtc`
(null for the current interval). Repeated observations extend
`LastObservedAtUtc`; older or duplicate timestamps do not alter the current
state. Existing measurements without `Valid` do not establish availability.
If no new messages arrive, the last explicit status remains unchanged; compare
`LastObservedAtUtc` with a monitoring timeout to identify a **stale/unknown**
connection rather than interpreting silence as `Valid: false`.

For the actual customer switch state, publish `Variable = Schaltzustand` and
`Type = Schaltzustand` (or `CustomerMeter`) to `optimizer.fielddata`. The
Boolean `Value` is stored in `optimizer_field_data` as 1 for on / 0 for off,
linked to the customer number. Numeric 1 and 0 are also accepted. This is
the *measured* state, distinct from the optimizer's intended `ShouldSwitch`.
For example:

```json
{
  "Station": "Kunde_1",
  "Variable": "Schaltzustand",
  "Type": "Schaltzustand",
  "Customer": "12345",
  "Timestamp": "2026-10-23T10:04:30+02:00",
  "Value": false
}
```

`Valid` is ignored for all measurements other than
`CustomerMeter` / `RequiredPowerWatt`, even if Node-RED sends it. It does not
change customer availability or suppress a switch-state measurement. Node-RED's
`msg.payload.value` must be copied to the top-level `Value` of the outgoing
RabbitMQ JSON. The sender must also include `Timestamp`. As with other field
data, this is one stored measurement per message, not just per state change.

## Grafana dashboards

Import `grafana/dashboards/optimizer-current-session.json` and
`grafana/dashboards/optimizer-lifetime.json` through Grafana's **Dashboards > New >
Import**. Create a **PostgreSQL data source** pointing to the same database as
the persister worker first; map **Optimizer PostgreSQL** to it once when
importing each JSON file. The dashboards have no data-source selector.
Grafana's own PostgreSQL storage configured
with `GF_DATABASE_*` does **not** automatically create a query data source. Use
read-only database credentials for the data source; do not store passwords in
the dashboard JSON. The running local stack currently stores the new field
measurements in `dlstannhausen_test`; `soweit_optimizer` is a different database
and does not contain those measurements. Check the worker's active connection
configuration when choosing a data source.

The current-session dashboard defaults to the most recently created *open*
session (`EndedAtUtc IS NULL`). Its session selector also allows inspecting
completed sessions; extend the dashboard time range beyond the default 15 minutes
when viewing an older one. Field measurements have no `SessionId`, so they
are correlated with a session only by their timestamps falling between the
session start and end. With no open session, "Aktuelle Session" shows no session
data rather than silently selecting an old one.

The lifetime dashboard initially shows the whole recorded period from January
2026 onward; the Grafana time picker controls the time-series and
switch-transition panels. Total counts and the session table include all
records regardless of the time picker. Long ranges are downsampled to
interval averages for performance. Both dashboards display `ShouldSwitch`
as the optimizer's *intended* switching decision, not a measured contact
state. The lifetime **Soll-Schaltzustand und Offline je Kunde** panel also
appears directly below the optimizer PV/consumption chart, in place of the
former **Soll-EIN je Optimierer-Lauf** panel. It shows explicit offline
transitions (0 = AUS, 1 = EIN, 2 = Offline) and carries
the last known state across session boundaries for visualization, without
interpreting missing messages as offline. A final point at the selected time
range's end keeps each known customer state visible to the right edge.
"Calculated PV surplus" is `max(AvailablePvPowerWatt -
ConsumedPowerWatt, 0)` from `run` events, not measured export. Field power
charts for PV, stations, and DLS include only messages whose `Variable` is
`PowerWatt`. The customer chart includes `Leistung` (as sent by the current
customer meters) and `PowerWatt`, keeps those series separate, and does not
assume a unit for `Leistung`. The **Benötigte Leistung je Kunde** charts
instead use the optimizer's `RequiredPowerWatt` from `run` events; the
current-session dashboard also lists the last per-customer demand beside
the corresponding intended switching decision. Its separate **Aktuell benötigte
Leistung je Kunde (Node-RED)** panel shows `CustomerMeter` measurements with
`Variable = RequiredPowerWatt`, joined to the customer by `CustomerId` and
limited to the selected session by timestamp. It does not replace the
optimizer's `RequiredPowerWatt` curve. Before Node-RED starts sending that
variable, the new panel has no data.
