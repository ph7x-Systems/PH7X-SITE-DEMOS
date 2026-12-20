# Workload

One synthetic read asks for a price, always 42. A Python driver opens loopback HTTP
requests against a TypeScript gateway. The gateway checks Redis only in the two cache
cases. It enqueues an attempt on a real RabbitMQ exclusive queue and consumes with
prefetch 12 in the same process. Each delivery goes over HTTP to ASP.NET Core, where
Npgsql obtains a connection to execute a PostgreSQL query. Acknowledgement follows
completion or explicit expiry. The gateway holds the response promise locally.
Restarting a gateway is outside this model.

The paced schedule issues 90 independent arrivals each second for seven seconds.
The next slot does not wait for a response. The CSV records maximum submission lag.
The other workload has 2, 4, 8 or 16 concurrent clients, no think time and a three
second admission window. It measures **closed** performance, with elapsed time through
the final response. A timeout frees a client to issue a fresh read before the previous
read finishes. Neither workload models human browsing.

Prime each pool with a second at 60 arrivals/s, then run three shuffled blocks in one
session. Drain all pending work and reset counters and the price before each trial.
Processes, allocator state, open connections and caches can carry over. The two
sessions use fresh services. Different sessions can have different background load.
