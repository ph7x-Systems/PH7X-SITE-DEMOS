# How to read one observation

Each JSON file is a complete trial with a UTC start, end load averages (1, 5, 15 minutes),
block, case, effective policy and three arrays. The directory's machine.json applies to every
trial. It gives the host, initial load, runtime versions and capture source digests.
The Compose file pins multi-platform image digests. The driver requires Linux cgroup v2.
Time within an array is monotonic. All elapsed times below are milliseconds.

* requests, in response order: gateway ID, gateway start, gateway finish, outcome, cache
  disposition, scheduled driver start, actual driver start, driver finish. An HTTP success
  carrying an application timeout is a timeout. The driver raises on transport failures.
  A joined request reads a missing key and shares someone else's refill.
* attempts, in submission order: gateway ID, attempt number starting at one, enqueue,
  consumer start, requested SQL sleep, measured pool acquisition, measured SQL hold,
  consumer finish, OpenTelemetry consumer span duration, deadline test (one if timely).
  The duration comes from a local SDK span, with no external collector. Hold includes
  execution and round trip to PostgreSQL, excluding disposal. Zero sleep means the
  consumer discarded expired work. The last attempt of an OK miss or uncached request
  delivered its result. The application outcome takes precedence over the consumer's
  deadline test if the gateway timer already fired. There are no writes to the business
  database. Repeated reads do not imply duplicate commits.
* readings: gateway time, outstanding attempts including consumers, RabbitMQ ready depth,
  active SQL count at the worker, resource counters by service. Probes are concurrent
  but not atomic, about 100 ms apart plus collection time. Each counter pair contains
  cumulative CPU seconds and current bytes. Linux process RSS for the driver, gateway
  and worker, cgroup memory.current for the three containers. The latter can include
  file cache. A core is a CPU second per elapsed second. Never sum memory across these
  scopes to estimate a working set. Health reads check HTTP and broker reachability,
  not every downstream dependency or the ability to meet a deadline.

Driver zero is just after the gateway reset round trip. Use driver deltas for latency,
gateway deltas for queue wait, worker deltas for pool time. Do not subtract raw clocks
across services. Aligned bins are descriptive. A boundary event may land in adjacent
bins. Resource averages run through drain and can cover different durations.
