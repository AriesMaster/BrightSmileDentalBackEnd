# Production observability

BrightSmileDental exports metrics, traces and (once deployed and verified) structured operational logs via OTLP over HTTPS to Grafana Cloud. No new package or collector is required. Existing Render OTEL environment variables configure the exporter; ingestion credentials must permit logs write as well as metrics and traces.

## Logs

The OpenTelemetry logging provider exports the dedicated `BrightSmileDEntal.Observability` category: application startup and HTTP request completion with route template, method, status and elapsed milliseconds. HTTP 4xx and 5xx produce Warning and Error respectively. Successful health probes are omitted to avoid noisy periodic logs. Existing local console logging remains unchanged. Request bodies, headers, raw URLs, exception objects and credentials are not included in these operational events. Request logs can correlate with inbound traces when an active sampled span exists; authentication traces remain excluded.

In Grafana Explore select the Loki data source and run `{service_name="brightsmile-dental-api"}`. Verify startup and request records, and inspect a non-authentication request for its trace ID. Use the same time range in Tempo. Loki delivery is not yet verified.
