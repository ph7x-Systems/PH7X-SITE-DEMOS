# Interventions

The worker receives a delay selected when the consumer takes a message, never from a
wall-clock timer inside PostgreSQL. Deliveries starting in [2,3) seconds request 100 ms
instead of 25 ms in pg_sleep. Existing queries are allowed to finish. This models
occupied connections, not an actual failing database or a CPU-intensive query.
The no-pulse and closed controls always use 25 ms. In the cache pair the gateway
also schedules deletion of a preloaded price at 2 s. No further deletion is scheduled.
The 150 ms deadline in that pair is deliberate. Do not compare it as an isolated
change to the standard 55 ms arm.

The per-attempt timer starts at publication. A timeout normally leaves the job live.
A fresh attempt gets a full new budget. There is no global deadline or jitter.
The breaker opens to new callers for 400 ms after four consecutive observed attempt
timeouts, resetting the streak on success. Existing calls can still retry. It is
a simple local policy without a single half-open probe. Bounded rejects an attempt
at eight outstanding jobs, including those in service. Controlled combines that cap,
one attempt and expiry at dequeue. Rescue changes policy two seconds after the
pulse ends. It stops retrying on subsequent timeouts and discards stale deliveries.
It cannot cancel a query already executing. See src/gateway.ts for exact ordering.
