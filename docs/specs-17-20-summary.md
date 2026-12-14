# Specs 17 to 20: done

Finished 2026-12-13. `dotnet build` is clean; `dotnet test` gives 1438 passed and 26 skipped (tests that
need a database, Redis or cluster and are off by default). Nothing was pushed.

## What was built

- **17, dashboard foundations:** bindings (paths and C# expressions), live data sources, data grid, log
  viewer, time-series chart, alerts list with pop-ups and Windows notifications, `enabled`/`tooltip`/colours,
  status light. Sample: `samples/dashboard.oworld.json`.
- **18, Kubernetes, watching:** cluster, resources, pod logs, resource details, health rules,
  port-forward. Sample: `samples/kubernetes.oworld.json`.
- **19, operations:** read-only by default, confirmed and logged changes, restart, scale, delete, apply
  YAML with a preview, secret form, PowerShell script runner.
- **20, observability:** Prometheus queries and alerts, Loki logs, RabbitMQ queues, thresholds. Sample:
  `samples/observability.oworld.json`.

Spec 21 (bash) is not agreed and was not built.

## Not verified

- **Prometheus, Loki and RabbitMQ have never talked to a real server.** They were tested against made-up
  answers, in unit tests and in the running app. Pulling test images needs a disk space check, which
  means reading node statistics, and the run was not allowed to do that.
- Health rules for nodes and Argo CD: fake data only.

## Please check by hand

1. A critical alert shows a Windows notification, also with the window minimized.
2. The observability sample against your own Prometheus, Loki and RabbitMQ (add a secret `rabbitmq`
   holding `user:password`, and set the addresses).
3. The secret form and apply-YAML confirmations read the way you want before using them on a real
   cluster. Turn `confirmByName` on for production.
4. The script runner with one of your own scripts. It only reads `param` blocks; `securestring`
   parameters are not supported.

## Deviations and choices

- Added a built-in **Text table** data source (CSV text), so a sample needs no server.
- Loki "follow" polls `query_range`; it does not use the WebSocket tail.
- Thresholds are text: `> 1000` on a Prometheus query; one line per queue (`orders > 1000 for 5`) on
  RabbitMQ.
- Apply handles the namespaced kinds the extension knows, not every kind.
- Scripts run with `-ExecutionPolicy RemoteSigned`. Parameters named like secrets are masked and not
  logged.
- Other small choices are listed step by step in [autopilot-log.md](autopilot-log.md).

## Things to know about the run

- **Your secret store was read once.** The app keeps it under `%LOCALAPPDATA%`, and `--data` does not
  move it. The real-app check of the secret form lists the store's key names in a dropdown, so it read
  them. Nothing was written, printed or logged. A `--secrets <file>` option would let checks avoid this.
- One commit (`ec6dd32`) does not build: a new sample test had an unused function, and the tests had run
  old binaries. The next commit (`419ac53`) fixes it.
- `Search_300Topics_IsFast` sometimes fails when the machine is busy (a timing limit); it passes on a
  second run. It may be worth loosening.
- The test namespace still holds the `mssql` deployment that was there before; it was not touched.
